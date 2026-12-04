using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    [Serializable]
    public class SwarmDecisionTraceRecord
    {
        public string taskId = "";
        public string selectedRobotUid = "";
        public string allocationStrategy = "";
        public bool hasUtilityScore = false;
        public float utilityScore = 0f;
        public string costComponentsSummary = "UNAVAILABLE";
        public string robotAvailability = "UNAVAILABLE";
        public float taskPriority = 0f;
        public string eligibilityConstraints = "UNAVAILABLE";
        public string taskOwnership = "";
        public string reassignmentReason = "";
        public bool faultDetected = false;
        public int missionEpoch = 0;
        public string recoveryOutcome = "";
        public string rawSource = "backend";
    }

    /// <summary>
    /// Task 4: Explainable Swarm Decision Interface.
    /// Renders ONLY backend-provided decision trace and timeline records.
    /// NEVER invents explanations when decision traces are absent from backend outputs.
    /// </summary>
    public class ExplainableDecisionController : MonoBehaviour
    {
        public FleetStateStore fleetStore;
        public VResqSwarmApiClient apiClient;

        private readonly List<SwarmDecisionTraceRecord> _decisions = new List<SwarmDecisionTraceRecord>();
        private readonly List<string> _timelineEntries = new List<string>();
        private const int MaxEntries = 40;

        public IReadOnlyList<SwarmDecisionTraceRecord> Decisions => _decisions;
        public IReadOnlyList<string> TimelineEntries => _timelineEntries;

        private void OnEnable()
        {
            if (apiClient == null) apiClient = VResqSwarmApiClient.Instance;
            if (apiClient != null)
            {
                apiClient.OnLevel5StatusReceived += IngestLevel5Status;
                apiClient.OnSwarmTimelineReceived += IngestTimeline;
            }
        }

        private void OnDisable()
        {
            if (apiClient != null)
            {
                apiClient.OnLevel5StatusReceived -= IngestLevel5Status;
                apiClient.OnSwarmTimelineReceived -= IngestTimeline;
            }
        }

        public void IngestLevel5Status(JObject root)
        {
            if (root == null) return;
            var l5 = root["level5"] as JObject ?? root;
            int epoch = l5.Value<int?>("mission_epoch") ?? 0;
            string strategy = l5.Value<string>("allocation_algorithm") ?? "";

            var traces = l5["decision_traces"] as JArray ?? l5["allocations"] as JArray;
            if (traces == null) return;

            _decisions.Clear();
            foreach (var tok in traces)
            {
                var o = tok as JObject;
                if (o == null) continue;
                var rec = new SwarmDecisionTraceRecord
                {
                    taskId = o.Value<string>("task_id") ?? "",
                    selectedRobotUid = o.Value<string>("selected_robot") ?? o.Value<string>("owner_uid") ?? "",
                    allocationStrategy = o.Value<string>("algorithm") ?? strategy,
                    hasUtilityScore = o["utility"] != null || o["score"] != null,
                    utilityScore = o.Value<float?>("utility") ?? o.Value<float?>("score") ?? 0f,
                    costComponentsSummary = o["cost_components"] != null ? o["cost_components"].ToString(Newtonsoft.Json.Formatting.None) : "UNAVAILABLE",
                    robotAvailability = o.Value<string>("availability") ?? "UNAVAILABLE",
                    taskPriority = o.Value<float?>("priority") ?? 0f,
                    eligibilityConstraints = o.Value<string>("eligibility") ?? o.Value<string>("required_role") ?? "UNAVAILABLE",
                    taskOwnership = o.Value<string>("owner_uid") ?? "",
                    reassignmentReason = o.Value<string>("reassignment_reason") ?? "",
                    faultDetected = o.Value<bool?>("fault_detected") ?? false,
                    missionEpoch = o.Value<int?>("mission_epoch") ?? epoch,
                    recoveryOutcome = o.Value<string>("recovery_outcome") ?? ""
                };
                _decisions.Add(rec);
            }
        }

        public void IngestTimeline(JObject root)
        {
            if (root == null) return;
            var arr = root["timeline"] as JArray ?? root["items"] as JArray ?? root["events"] as JArray;
            if (arr == null) return;

            _timelineEntries.Clear();
            int start = Math.Max(0, arr.Count - MaxEntries);
            for (int i = start; i < arr.Count; i++)
            {
                var ev = arr[i] as JObject;
                if (ev == null)
                {
                    _timelineEntries.Add(arr[i].ToString());
                    continue;
                }
                string ts = ev.Value<string>("ts") ?? ev.Value<string>("timestamp") ?? "";
                string type = ev.Value<string>("event") ?? ev.Value<string>("type") ?? "event";
                string detail = ev.Value<string>("detail") ?? ev.Value<string>("reason") ?? ev.ToString(Newtonsoft.Json.Formatting.None);
                _timelineEntries.Add(string.Format("[{0}] {1}: {2}", ts, type, detail));
            }
        }

        public string BuildExplainableSummary()
        {
            var sb = new StringBuilder(512);
            sb.AppendLine("=== EXPLAINABLE SWARM DECISIONS (BACKEND-AUTHORITATIVE) ===");
            if (_decisions.Count == 0)
            {
                sb.AppendLine("Decision trace unavailable from backend (no fabricated explanations).");
            }
            else
            {
                foreach (var d in _decisions)
                {
                    sb.AppendLine(string.Format(
                        "Task={0} -> Robot={1} | Algo={2} | Epoch=E{3} | Pri={4:F1} | Utility={5} | Costs={6} | Avail={7} | Elig={8} | Fault={9}{10}{11}",
                        d.taskId,
                        string.IsNullOrEmpty(d.selectedRobotUid) ? "UNASSIGNED" : d.selectedRobotUid,
                        string.IsNullOrEmpty(d.allocationStrategy) ? "UNAVAILABLE" : d.allocationStrategy,
                        d.missionEpoch,
                        d.taskPriority,
                        d.hasUtilityScore ? d.utilityScore.ToString("F3") : "UNAVAILABLE",
                        d.costComponentsSummary,
                        d.robotAvailability,
                        d.eligibilityConstraints,
                        d.faultDetected ? "YES" : "NO",
                        string.IsNullOrEmpty(d.reassignmentReason) ? "" : " | Reassign=" + d.reassignmentReason,
                        string.IsNullOrEmpty(d.recoveryOutcome) ? "" : " | Recovery=" + d.recoveryOutcome
                    ));
                }
            }

            if (_timelineEntries.Count > 0)
            {
                sb.AppendLine("--- Recent Mission Timeline (" + _timelineEntries.Count + ") ---");
                int show = Math.Min(6, _timelineEntries.Count);
                for (int i = _timelineEntries.Count - show; i < _timelineEntries.Count; i++)
                    sb.AppendLine(" " + _timelineEntries[i]);
            }
            return sb.ToString();
        }
    }
}
