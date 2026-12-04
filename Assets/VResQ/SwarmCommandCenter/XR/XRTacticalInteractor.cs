using UnityEngine;
using UnityEngine.EventSystems;

namespace VResQ.SwarmCommandCenter
{
    /// <summary>
    /// Phase U12: XR + Desktop Tactical Table & Wrist Menu Interactor.
    /// - Reuses existing XR Interaction Toolkit EventSystem (never creates duplicate EventSystems).
    /// - Suppresses manual robot drive while interacting with menus via OperatorModeManager.
    /// - Supports Desktop mouse click & XR ray hit on TacticalTableDigitalTwin for waypoint preview.
    /// </summary>
    public class XRTacticalInteractor : MonoBehaviour
    {
        public OperatorModeManager modeManager;
        public TacticalTableDigitalTwin tacticalTable;
        public MissionPlannerController missionPlanner;
        public Transform commandCenterCanvasRoot;
        public Transform wristMenuRoot;

        [Header("Comfort Placement")]
        public float comfortableDistanceMeters = 1.6f;
        public float panelVerticalOffsetMeters = -0.1f;

        public void ToggleMenuFocus(bool interactingWithMenu)
        {
            modeManager?.SetMenuInteractionActive(interactingWithMenu);
        }

        public void ToggleWristMenu()
        {
            if (wristMenuRoot != null)
                wristMenuRoot.gameObject.SetActive(!wristMenuRoot.gameObject.activeSelf);
        }

        public void RecenterCommandCenterToHead(Transform headCamera)
        {
            if (commandCenterCanvasRoot == null || headCamera == null) return;
            Vector3 fwd = headCamera.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            commandCenterCanvasRoot.position = headCamera.position + fwd * comfortableDistanceMeters + Vector3.up * panelVerticalOffsetMeters;
            commandCenterCanvasRoot.rotation = Quaternion.LookRotation(fwd, Vector3.up);
        }

        public bool HandleTableHitWorldPoint(Vector3 worldHitPoint, out string statusMessage)
        {
            if (tacticalTable == null || missionPlanner == null)
            {
                statusMessage = "Tactical table or MissionPlanner not wired.";
                return false;
            }
            Vector3 localHit = tacticalTable.tableRoot.InverseTransformPoint(worldHitPoint);
            Vector2 backendCm = tacticalTable.TableLocalToBackendCm(localHit);
            bool ok = missionPlanner.AddWaypointDraft(backendCm, "explore", 1.0f, out string err);
            statusMessage = ok ? ("Draft waypoint added at (" + backendCm.x.ToString("F1") + ", " + backendCm.y.ToString("F1") + ") cm") : err;
            return ok;
        }

        public static int CountSceneEventSystems()
        {
            return UnityEngine.Object.FindObjectsByType<EventSystem>(FindObjectsSortMode.None).Length;
        }
    }
}
