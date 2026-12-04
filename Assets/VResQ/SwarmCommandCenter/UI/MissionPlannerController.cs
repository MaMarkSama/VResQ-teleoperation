using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    [Serializable]
    public class PlannedTaskDraft
    {
        public string taskId;
        public string taskType = "explore";
        public Vector2 targetCm;
        public float priority = 1.0f;
        public string requiredRole = "";
        public string assignedNodeUid = "";
        public bool reachable = true;
        public string reachabilityNote = "OK";
    }

    [Serializable]
    public class NoGoZoneDraft
    {
        public string zoneId;
        public Vector2 centerCm;
        public float radiusCm = 35f;
    }

    [Serializable]
    public class ExplorationRegionDraft
    {
        public string regionId;
        public Vector2 minCm;
        public Vector2 maxCm;
        public float gridSpacingCm = 60f;
    }

    [Serializable]
    public class SimObstacleDraft
    {
        public string obstacleId;
        public Vector2 centerCm;
        public float radiusCm = 25f;
    }

    /// <summary>
    /// Phase U5 + Task 2: Interactive Mission Authoring Controller.
    /// Supports point-and-click & XR-ray waypoints, exploration region drawing,
    /// robot assignment (rejecting ComputeRelay nodes), No-Go zone drawing,
    /// simulation obstacle editing, reachability preview, backend dry-run/validation,
    /// and full Undo/Redo for uncommitted mission edits.
    /// Mission editing is strictly separated from execution; map clicks NEVER move robots.
    /// </summary>
    public class MissionPlannerController : MonoBehaviour
    {
        private sealed class PlanSnapshot
        {
            public List<PlannedTaskDraft> tasks;
            public List<NoGoZoneDraft> noGoZones;
            public List<ExplorationRegionDraft> regions;
            public List<SimObstacleDraft> simObstacles;
        }

        [Header("Dependencies")]
        public FleetStateStore fleetStore;
        public SafetyAuthorityGuard safetyGuard;
        public VResqSwarmApiClient apiClient;

        [Header("Arena Bounds (Backend cm)")]
        public Vector2 arenaMinCm = new Vector2(-180f, -180f);
        public Vector2 arenaMaxCm = new Vector2(180f, 180f);
        public int maxUndoDepth = 32;

        private readonly List<PlannedTaskDraft> _draftTasks = new List<PlannedTaskDraft>();
        private readonly List<NoGoZoneDraft> _noGoZones = new List<NoGoZoneDraft>();
        private readonly List<ExplorationRegionDraft> _regions = new List<ExplorationRegionDraft>();
        private readonly List<SimObstacleDraft> _simObstacles = new List<SimObstacleDraft>();
        private readonly Stack<PlanSnapshot> _undoStack = new Stack<PlanSnapshot>();
        private readonly Stack<PlanSnapshot> _redoStack = new Stack<PlanSnapshot>();

        public IReadOnlyList<PlannedTaskDraft> DraftTasks => _draftTasks;
        public IReadOnlyList<NoGoZoneDraft> NoGoZones => _noGoZones;
        public IReadOnlyList<ExplorationRegionDraft> ExplorationRegions => _regions;
        public IReadOnlyList<SimObstacleDraft> SimObstacles => _simObstacles;
        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;
        public string LastValidationMessage { get; private set; } = "No mission validated yet (editing is preview-only).";

        public event Action OnPlanChanged;

        public bool AddWaypointDraft(Vector2 targetCm, string taskType, float priority, out string error)
        {
            if (!ValidatePointClearance(targetCm, out error))
                return false;

            PushUndoSnapshot();
            _draftTasks.Add(new PlannedTaskDraft
            {
                taskId = "wp-" + (_draftTasks.Count + 1),
                taskType = string.IsNullOrWhiteSpace(taskType) ? "explore" : taskType,
                targetCm = targetCm,
                priority = Mathf.Clamp(priority, 0.1f, 10f),
                reachable = true,
                reachabilityNote = "Clear"
            });
            error = "";
            OnPlanChanged?.Invoke();
            return true;
        }

        public bool AddExplorationRegion(Vector2 cornerA, Vector2 cornerB, float gridSpacingCm, out int generatedWaypoints, out string error)
        {
            generatedWaypoints = 0;
            Vector2 min = new Vector2(Mathf.Min(cornerA.x, cornerB.x), Mathf.Min(cornerA.y, cornerB.y));
            Vector2 max = new Vector2(Mathf.Max(cornerA.x, cornerB.x), Mathf.Max(cornerA.y, cornerB.y));
            if (min.x < arenaMinCm.x || max.x > arenaMaxCm.x || min.y < arenaMinCm.y || max.y > arenaMaxCm.y)
            {
                error = "Exploration region exceeds arena bounds.";
                return false;
            }
            if ((max.x - min.x) < 15f || (max.y - min.y) < 15f)
            {
                error = "Exploration region too small (min 15x15 cm).";
                return false;
            }

            PushUndoSnapshot();
            float step = Mathf.Clamp(gridSpacingCm, 25f, 150f);
            _regions.Add(new ExplorationRegionDraft
            {
                regionId = "region-" + (_regions.Count + 1),
                minCm = min,
                maxCm = max,
                gridSpacingCm = step
            });

            for (float y = min.y + step * 0.5f; y <= max.y; y += step)
            {
                for (float x = min.x + step * 0.5f; x <= max.x; x += step)
                {
                    var pt = new Vector2(x, y);
                    if (ValidatePointClearance(pt, out _))
                    {
                        _draftTasks.Add(new PlannedTaskDraft
                        {
                            taskId = "reg-" + _regions.Count + "-wp-" + (_draftTasks.Count + 1),
                            taskType = "explore",
                            targetCm = pt,
                            priority = 1.0f,
                            reachable = true,
                            reachabilityNote = "Generated from region-" + _regions.Count
                        });
                        generatedWaypoints++;
                    }
                }
            }
            error = "";
            LastValidationMessage = "Drafted exploration region with " + generatedWaypoints + " preview waypoints (not executed).";
            OnPlanChanged?.Invoke();
            return true;
        }

        public bool AssignRobotToDraftTask(string taskId, string nodeUid, out string error)
        {
            var task = _draftTasks.Find(t => t.taskId == taskId);
            if (task == null)
            {
                error = "Draft task not found: " + taskId;
                return false;
            }
            if (fleetStore != null && !string.IsNullOrEmpty(nodeUid))
            {
                var node = fleetStore.GetNode(nodeUid);
                if (node == null)
                {
                    error = "Unknown node_uid: " + nodeUid;
                    return false;
                }
                if (node.nodeKind == NodeKind.ComputeRelay)
                {
                    error = "Relay node (" + node.nodeName + ") cannot be assigned mobile tasks.";
                    return false;
                }
            }
            PushUndoSnapshot();
            task.assignedNodeUid = nodeUid ?? "";
            error = "";
            OnPlanChanged?.Invoke();
            return true;
        }

        public void AddNoGoZone(Vector2 centerCm, float radiusCm)
        {
            PushUndoSnapshot();
            _noGoZones.Add(new NoGoZoneDraft
            {
                zoneId = "nogo-" + (_noGoZones.Count + 1),
                centerCm = centerCm,
                radiusCm = Mathf.Max(10f, radiusCm)
            });
            ReevaluateReachability();
            OnPlanChanged?.Invoke();
        }

        public void AddSimObstacle(Vector2 centerCm, float radiusCm)
        {
            PushUndoSnapshot();
            _simObstacles.Add(new SimObstacleDraft
            {
                obstacleId = "obs-" + (_simObstacles.Count + 1),
                centerCm = centerCm,
                radiusCm = Mathf.Max(8f, radiusCm)
            });
            ReevaluateReachability();
            OnPlanChanged?.Invoke();
        }

        public void ClearDrafts()
        {
            if (_draftTasks.Count == 0 && _regions.Count == 0 && _noGoZones.Count == 0 && _simObstacles.Count == 0) return;
            PushUndoSnapshot();
            _draftTasks.Clear();
            _regions.Clear();
            _noGoZones.Clear();
            _simObstacles.Clear();
            OnPlanChanged?.Invoke();
        }

        public bool Undo()
        {
            if (_undoStack.Count == 0) return false;
            _redoStack.Push(CaptureSnapshot());
            RestoreSnapshot(_undoStack.Pop());
            OnPlanChanged?.Invoke();
            return true;
        }

        public bool Redo()
        {
            if (_redoStack.Count == 0) return false;
            _undoStack.Push(CaptureSnapshot());
            RestoreSnapshot(_redoStack.Pop());
            OnPlanChanged?.Invoke();
            return true;
        }

        public int ReevaluateReachability(float robotClearanceRadiusCm = 17.8f)
        {
            int reachableCount = 0;
            foreach (var t in _draftTasks)
            {
                if (!ValidatePointClearance(t.targetCm, out string reason, robotClearanceRadiusCm))
                {
                    t.reachable = false;
                    t.reachabilityNote = reason;
                }
                else
                {
                    t.reachable = true;
                    t.reachabilityNote = "Reachable (preview)";
                    reachableCount++;
                }
            }
            return reachableCount;
        }

        public bool ValidatePointClearance(Vector2 targetCm, out string error, float extraRadiusCm = 0f)
        {
            if (targetCm.x < arenaMinCm.x || targetCm.x > arenaMaxCm.x || targetCm.y < arenaMinCm.y || targetCm.y > arenaMaxCm.y)
            {
                error = "Waypoint outside arena bounds.";
                return false;
            }
            foreach (var z in _noGoZones)
            {
                if (Vector2.Distance(targetCm, z.centerCm) <= z.radiusCm + extraRadiusCm)
                {
                    error = "Waypoint falls inside No-Go zone (" + z.zoneId + ").";
                    return false;
                }
            }
            foreach (var obs in _simObstacles)
            {
                if (Vector2.Distance(targetCm, obs.centerCm) <= obs.radiusCm + extraRadiusCm)
                {
                    error = "Waypoint blocked by simulation obstacle (" + obs.obstacleId + ").";
                    return false;
                }
            }
            if (fleetStore != null)
            {
                foreach (var uz in fleetStore.UncertainZones)
                {
                    if (Vector2.Distance(targetCm, uz.centerCm) <= uz.radiusCm + extraRadiusCm)
                    {
                        error = "Waypoint falls inside disconnected-robot uncertain exclusion zone (" + uz.nodeUid + ").";
                        return false;
                    }
                }
            }
            error = "";
            return true;
        }

        /// <summary>Dry-run validation against SafetyAuthorityGuard before committing any task to backend.</summary>
        public bool DryRunValidatePhysicalSubmission(string targetNodeUid, out string report)
        {
            if (_draftTasks.Count == 0)
            {
                report = "Dry-run failed: no planned tasks in draft.";
                LastValidationMessage = report;
                return false;
            }
            int reachable = ReevaluateReachability();
            if (reachable < _draftTasks.Count)
            {
                report = "Dry-run rejected: " + (_draftTasks.Count - reachable) + " draft waypoint(s) are unreachable.";
                LastValidationMessage = report;
                return false;
            }
            if (safetyGuard != null && !safetyGuard.ValidatePhysicalMissionRequest(targetNodeUid, out string reason))
            {
                report = "Dry-run rejected: " + reason;
                LastValidationMessage = report;
                return false;
            }
            report = "Dry-run passed (" + _draftTasks.Count + " reachable tasks validated). Ready for authenticated submission.";
            LastValidationMessage = report;
            return true;
        }

        public bool CommitDraftTasksToBackend(string targetNodeUid, string algorithm, out string message)
        {
            if (!DryRunValidatePhysicalSubmission(targetNodeUid, out message))
                return false;
            if (apiClient == null)
            {
                message = "API client not wired.";
                return false;
            }

            foreach (var t in _draftTasks)
            {
                apiClient.SendAuthenticatedPost("/api/swarm/level5/task", new JObject
                {
                    ["task_id"] = t.taskId,
                    ["x"] = t.targetCm.x,
                    ["y"] = t.targetCm.y,
                    ["task_type"] = t.taskType,
                    ["priority"] = t.priority,
                    ["required_role"] = t.requiredRole
                });
            }
            apiClient.SendAuthenticatedPost("/api/swarm/level5/allocate", new JObject
            {
                ["algorithm"] = string.IsNullOrEmpty(algorithm) ? "balanced_spatial" : algorithm
            });
            message = "Submitted " + _draftTasks.Count + " tasks to authoritative backend (" + algorithm + ").";
            LastValidationMessage = message;
            return true;
        }

        private void PushUndoSnapshot()
        {
            _undoStack.Push(CaptureSnapshot());
            _redoStack.Clear();
            while (_undoStack.Count > Mathf.Max(4, maxUndoDepth))
            {
                // Trim oldest by rebuilding (stack is small <= 32)
                var arr = _undoStack.ToArray();
                _undoStack.Clear();
                for (int i = maxUndoDepth - 1; i >= 0; i--)
                    _undoStack.Push(arr[i]);
            }
        }

        private PlanSnapshot CaptureSnapshot()
        {
            var s = new PlanSnapshot
            {
                tasks = new List<PlannedTaskDraft>(_draftTasks.Count),
                noGoZones = new List<NoGoZoneDraft>(_noGoZones.Count),
                regions = new List<ExplorationRegionDraft>(_regions.Count),
                simObstacles = new List<SimObstacleDraft>(_simObstacles.Count)
            };
            foreach (var t in _draftTasks)
                s.tasks.Add(new PlannedTaskDraft { taskId = t.taskId, taskType = t.taskType, targetCm = t.targetCm, priority = t.priority, requiredRole = t.requiredRole, assignedNodeUid = t.assignedNodeUid, reachable = t.reachable, reachabilityNote = t.reachabilityNote });
            foreach (var z in _noGoZones)
                s.noGoZones.Add(new NoGoZoneDraft { zoneId = z.zoneId, centerCm = z.centerCm, radiusCm = z.radiusCm });
            foreach (var r in _regions)
                s.regions.Add(new ExplorationRegionDraft { regionId = r.regionId, minCm = r.minCm, maxCm = r.maxCm, gridSpacingCm = r.gridSpacingCm });
            foreach (var o in _simObstacles)
                s.simObstacles.Add(new SimObstacleDraft { obstacleId = o.obstacleId, centerCm = o.centerCm, radiusCm = o.radiusCm });
            return s;
        }

        private void RestoreSnapshot(PlanSnapshot s)
        {
            _draftTasks.Clear(); _draftTasks.AddRange(s.tasks);
            _noGoZones.Clear(); _noGoZones.AddRange(s.noGoZones);
            _regions.Clear(); _regions.AddRange(s.regions);
            _simObstacles.Clear(); _simObstacles.AddRange(s.simObstacles);
        }
    }
}
