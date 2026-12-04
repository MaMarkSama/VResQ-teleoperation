using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    [Serializable]
    public class BenchmarkCsvEntry
    {
        public string domain;
        public string scenario;
        public bool missionCompleted;
        public float completionSeconds;
        public float coveragePct;
        public float overlapPct;
        public int collisions;
    }

    /// <summary>
    /// Phase U10: Strictly read-only Benchmark & Mission Replay loader/player.
    /// - Loads real MISSION_REPLAY.json and CSV benchmark exports.
    /// - Supports Play, Pause, Step, and Scrubbing.
    /// - Never reports timed-out runs (mission_completed=false) as successful completion times.
    /// - Zero physical command authority.
    /// </summary>
    public class BenchmarkReplayController : MonoBehaviour
    {
        public OperatorModeManager modeManager;
        public FleetStateStore fleetStore;

        [Header("Replay State (Read-Only)")]
        public bool isPlaying = false;
        public float playbackSpeed = 1.0f;
        public int currentFrameIndex = 0;
        public string loadedDomain = "NONE";

        private JArray _frames;
        private float _accumTime;
        private readonly List<BenchmarkCsvEntry> _csvEntries = new List<BenchmarkCsvEntry>();

        public int FrameCount => _frames != null ? _frames.Count : 0;
        public IReadOnlyList<BenchmarkCsvEntry> LoadedBenchmarks => _csvEntries;

        public bool LoadMissionReplayJson(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            try
            {
                var root = JObject.Parse(File.ReadAllText(path));
                _frames = root["frames"] as JArray;
                loadedDomain = root.Value<string>("domain") ?? "SIMULATED";
                currentFrameIndex = 0;
                isPlaying = false;
                if (modeManager != null) modeManager.SetMode(OperatorMode.REPLAY_MODE);
                ApplyFrame(0);
                return _frames != null && _frames.Count > 0;
            }
            catch
            {
                return false;
            }
        }

        public int LoadBenchmarkCsv(string csvPath)
        {
            _csvEntries.Clear();
            if (string.IsNullOrEmpty(csvPath) || !File.Exists(csvPath)) return 0;
            string[] lines = File.ReadAllLines(csvPath);
            if (lines.Length < 2) return 0;

            string[] headers = lines[0].Split(',');
            int idxDomain = Array.IndexOf(headers, "domain");
            int idxScenario = Array.IndexOf(headers, "scenario");
            if (idxScenario < 0) idxScenario = Array.IndexOf(headers, "experiment_group");
            int idxComp = Array.IndexOf(headers, "mission_completed");
            int idxTime = Array.IndexOf(headers, "mission_completion_s");
            if (idxTime < 0) idxTime = Array.IndexOf(headers, "completion_s");
            int idxCov = Array.IndexOf(headers, "coverage_pct");
            int idxOv = Array.IndexOf(headers, "overlap_pct");
            int idxCol = Array.IndexOf(headers, "collision_count");

            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                string[] cols = lines[i].Split(',');
                if (cols.Length < 4) continue;
                var e = new BenchmarkCsvEntry
                {
                    domain = idxDomain >= 0 && idxDomain < cols.Length ? cols[idxDomain] : "UNKNOWN",
                    scenario = idxScenario >= 0 && idxScenario < cols.Length ? cols[idxScenario] : "unknown",
                    missionCompleted = idxComp >= 0 && idxComp < cols.Length && string.Equals(cols[idxComp].Trim(), "true", StringComparison.OrdinalIgnoreCase),
                    completionSeconds = idxTime >= 0 && idxTime < cols.Length && float.TryParse(cols[idxTime], out float t) ? t : -1f,
                    coveragePct = idxCov >= 0 && idxCov < cols.Length && float.TryParse(cols[idxCov], out float c) ? c : 0f,
                    overlapPct = idxOv >= 0 && idxOv < cols.Length && float.TryParse(cols[idxOv], out float o) ? o : 0f,
                    collisions = idxCol >= 0 && idxCol < cols.Length && int.TryParse(cols[idxCol], out int col) ? col : 0
                };
                _csvEntries.Add(e);
            }
            return _csvEntries.Count;
        }

        public void Play()
        {
            if (modeManager != null) modeManager.SetMode(OperatorMode.REPLAY_MODE);
            if (FrameCount > 0) isPlaying = true;
        }

        public void Pause() => isPlaying = false;

        public void Step(int delta)
        {
            if (FrameCount == 0) return;
            isPlaying = false;
            currentFrameIndex = Mathf.Clamp(currentFrameIndex + delta, 0, FrameCount - 1);
            ApplyFrame(currentFrameIndex);
        }

        public void ScrubNormalized(float t01)
        {
            if (FrameCount == 0) return;
            currentFrameIndex = Mathf.Clamp(Mathf.RoundToInt(Mathf.Clamp01(t01) * (FrameCount - 1)), 0, FrameCount - 1);
            ApplyFrame(currentFrameIndex);
        }

        private void Update()
        {
            if (!isPlaying || FrameCount == 0) return;
            _accumTime += Time.deltaTime * Mathf.Max(0.1f, playbackSpeed);
            if (_accumTime >= 0.25f)
            {
                _accumTime = 0f;
                if (currentFrameIndex + 1 < FrameCount)
                {
                    currentFrameIndex++;
                    ApplyFrame(currentFrameIndex);
                }
                else
                {
                    isPlaying = false;
                }
            }
        }

        public static string FormatCompletionSummary(BenchmarkCsvEntry e)
        {
            if (e == null) return "N/A";
            if (!e.missionCompleted)
                return "TIMED OUT / NOT COMPLETED (t=" + (e.completionSeconds >= 0f ? e.completionSeconds.ToString("F1") + "s" : "n/a") + ")";
            return "COMPLETED in " + e.completionSeconds.ToString("F1") + "s";
        }

        private void ApplyFrame(int index)
        {
            if (fleetStore == null || _frames == null || index < 0 || index >= _frames.Count) return;
            var frame = _frames[index] as JObject;
            var robots = frame?["robots"] as JArray;
            if (robots == null) return;
            double now = Time.realtimeSinceStartupAsDouble;

            foreach (var tok in robots)
            {
                var r = tok as JObject;
                if (r == null) continue;
                string uid = r.Value<string>("node_uid") ?? "";
                if (string.IsNullOrEmpty(uid)) continue;
                var rec = fleetStore.GetNode(uid) ?? new FleetNodeRecord { nodeUid = uid, nodeName = "REPLAY " + uid };
                rec.domain = TelemetryDomain.ReplayReadOnly;
                rec.hwMode = "REPLAY";
                rec.poseCm = new Vector2(r.Value<float?>("x") ?? 0f, r.Value<float?>("y") ?? 0f);
                rec.headingRad = r.Value<float?>("theta") ?? 0f;
                rec.poseProvenance = "replay_recorded_" + loadedDomain.ToLowerInvariant();
                rec.estopLatched = r.Value<bool?>("faulted") ?? false;
                rec.physicalAutonomyEnabled = false;
                fleetStore.UpsertNode(rec, now);
            }
        }
    }
}
