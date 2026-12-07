using System;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

namespace VResQ.SwarmCommandCenter
{
    public enum OperationLayoutMode
    {
        PILOT_LAYOUT = 0,
        COMMANDER_LAYOUT = 1,
        HYBRID_LAYOUT = 2,
        ENGINEERING_LAYOUT = 3,
        MULTI_CAMERA_LAYOUT = 4,
        RESEARCH_LAYOUT = 5
    }

    [Serializable]
    public class LocalLayoutPreferences
    {
        public OperationLayoutMode layoutMode = OperationLayoutMode.PILOT_LAYOUT;
        public float hudScale = 1.0f;
        public bool sidebarsCollapsed = false;
        public bool fullscreenCamera = false;
        public bool tacticalMapExpanded = false;
        public bool drawerExpanded = false;
    }

    /// <summary>
    /// Phase O4 + V3.1 Task 2: Customizable Unified Operation Layout Manager.
    /// Supports 6 layout presets, expandable drawer, collapsible sidebars, fullscreen camera,
    /// expanded tactical map, adjustable HUD scale, persistent local layout preferences,
    /// and reset-to-default. All preferences are strictly local to the client and NEVER
    /// acquire control authority or initiate physical movement.
    /// </summary>
    public class OperationLayoutManager : MonoBehaviour
    {
        public static OperationLayoutManager Instance { get; private set; }

        [Header("Scene Visual Targets (Wired on SampleScene Unified Operation)")]
        public GameObject unifiedDrawerPanel;
        public RectTransform unifiedDrawerRect;
        public Transform unifiedCanvasRoot;
        public GameObject tacticalTableRoot;
        public Transform tacticalTableTransform;
        public GameObject[] optionalSidebarPanels;

        [Header("Local Workspace Preferences (Never Grants Motion Authority)")]
        [SerializeField] private OperationLayoutMode currentLayout = OperationLayoutMode.PILOT_LAYOUT;
        [SerializeField] private bool tacticalMapExpanded = false;
        [SerializeField] private bool sidebarsCollapsed = false;
        [SerializeField] private bool fullscreenCamera = false;
        [SerializeField] private bool drawerExpanded = false;
        [Range(0.75f, 1.35f)] [SerializeField] private float hudScale = 1.0f;

        private Vector3 _baseCanvasScale = new Vector3(0.00105f, 0.00105f, 0.00105f);

        public OperationLayoutMode CurrentLayout => currentLayout;
        public bool TacticalMapExpanded => tacticalMapExpanded;
        public bool SidebarsCollapsed => sidebarsCollapsed;
        public bool FullscreenCamera => fullscreenCamera;
        public bool DrawerExpanded => drawerExpanded;
        public float HudScale => hudScale;
        public int LayoutSwitchCount { get; private set; }

        public string DefaultPrefsPath => Path.Combine(Application.persistentDataPath, "vresq_v31_layout_prefs.json");

        public event Action<OperationLayoutMode, OperationLayoutMode> OnLayoutChanged;
        public event Action OnWorkspacePreferencesChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            if (unifiedCanvasRoot != null && unifiedCanvasRoot.localScale.x > 0f)
                _baseCanvasScale = unifiedCanvasRoot.localScale;
        }

        public void SetLayout(OperationLayoutMode nextLayout)
        {
            var prev = currentLayout;
            currentLayout = nextLayout;
            LayoutSwitchCount++;
            if (nextLayout != OperationLayoutMode.MULTI_CAMERA_LAYOUT)
                fullscreenCamera = false;

            ApplyVisualState();
            if (prev != nextLayout)
                OnLayoutChanged?.Invoke(prev, nextLayout);
            OnWorkspacePreferencesChanged?.Invoke();
        }

        public void SetTacticalMapExpanded(bool expanded)
        {
            tacticalMapExpanded = expanded;
            ApplyVisualState();
            OnWorkspacePreferencesChanged?.Invoke();
        }

        public void SetSidebarsCollapsed(bool collapsed)
        {
            sidebarsCollapsed = collapsed;
            ApplyVisualState();
            OnWorkspacePreferencesChanged?.Invoke();
        }

        public void SetFullscreenCamera(bool enabled)
        {
            fullscreenCamera = enabled;
            if (enabled)
            {
                sidebarsCollapsed = true;
                tacticalMapExpanded = false;
            }
            ApplyVisualState();
            OnWorkspacePreferencesChanged?.Invoke();
        }

        public void SetDrawerExpanded(bool expanded)
        {
            drawerExpanded = expanded;
            ApplyVisualState();
            OnWorkspacePreferencesChanged?.Invoke();
        }

        public void SetHudScale(float scale)
        {
            hudScale = Mathf.Clamp(scale, 0.75f, 1.35f);
            ApplyVisualState();
            OnWorkspacePreferencesChanged?.Invoke();
        }

        public void ResetToDefaultLayout()
        {
            currentLayout = OperationLayoutMode.PILOT_LAYOUT;
            tacticalMapExpanded = false;
            sidebarsCollapsed = false;
            fullscreenCamera = false;
            drawerExpanded = false;
            hudScale = 1.0f;
            ApplyVisualState();
            OnWorkspacePreferencesChanged?.Invoke();
        }

        public bool SaveLayoutPreferences(string path = null)
        {
            string target = string.IsNullOrEmpty(path) ? DefaultPrefsPath : path;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                var prefs = new LocalLayoutPreferences
                {
                    layoutMode = currentLayout,
                    hudScale = hudScale,
                    sidebarsCollapsed = sidebarsCollapsed,
                    fullscreenCamera = fullscreenCamera,
                    tacticalMapExpanded = tacticalMapExpanded,
                    drawerExpanded = drawerExpanded
                };
                File.WriteAllText(target, JsonConvert.SerializeObject(prefs, Formatting.Indented));
                return true;
            }
            catch { return false; }
        }

        public bool LoadLayoutPreferences(string path = null)
        {
            string target = string.IsNullOrEmpty(path) ? DefaultPrefsPath : path;
            if (!File.Exists(target)) return false;
            try
            {
                var prefs = JsonConvert.DeserializeObject<LocalLayoutPreferences>(File.ReadAllText(target));
                if (prefs == null) return false;
                currentLayout = prefs.layoutMode;
                hudScale = Mathf.Clamp(prefs.hudScale, 0.75f, 1.35f);
                sidebarsCollapsed = prefs.sidebarsCollapsed;
                fullscreenCamera = prefs.fullscreenCamera;
                tacticalMapExpanded = prefs.tacticalMapExpanded;
                drawerExpanded = prefs.drawerExpanded;
                ApplyVisualState();
                OnWorkspacePreferencesChanged?.Invoke();
                return true;
            }
            catch { return false; }
        }

        private bool embeddedCommandVisible;
        private bool routedWorkspace;
        private bool tablePage;

        public void SetWorkspaceBaseScale(Vector3 scale)
        {
            _baseCanvasScale = scale;
            ApplyVisualState();
        }

        public void SetEmbeddedCommandVisible(bool visible)
        {
            if (embeddedCommandVisible == visible) return;
            embeddedCommandVisible = visible;
            ApplyVisualState();
        }

        public void SetWorkspacePage(bool command, bool map)
        {
            routedWorkspace = true;
            embeddedCommandVisible = command;
            tablePage = map;
            ApplyVisualState();
        }

        private void ApplyVisualState()
        {
            bool showDrawer = !routedWorkspace && !embeddedCommandVisible && !fullscreenCamera && (currentLayout != OperationLayoutMode.PILOT_LAYOUT || drawerExpanded);
            bool showTable = routedWorkspace ? tablePage : !embeddedCommandVisible && !fullscreenCamera && (
                currentLayout == OperationLayoutMode.COMMANDER_LAYOUT ||
                currentLayout == OperationLayoutMode.HYBRID_LAYOUT ||
                currentLayout == OperationLayoutMode.RESEARCH_LAYOUT ||
                tacticalMapExpanded);

            if (unifiedDrawerPanel != null)
                unifiedDrawerPanel.SetActive(showDrawer);

            if (unifiedDrawerRect != null)
            {
                // Resizable drawer: compact centered in Hybrid so left/right HUD wings stay visible; wider when expanded
                float width = (drawerExpanded || currentLayout == OperationLayoutMode.ENGINEERING_LAYOUT) ? 1240f : 980f;
                float height = showTable ? 320f : 430f;
                float posY = showTable ? 115f : 55f;
                unifiedDrawerRect.sizeDelta = new Vector2(width, height);
                unifiedDrawerRect.anchoredPosition = new Vector2(0f, posY);
            }

            if (unifiedCanvasRoot != null)
            {
                unifiedCanvasRoot.localScale = _baseCanvasScale * hudScale;
                unifiedCanvasRoot.gameObject.SetActive(!embeddedCommandVisible);
            }

            if (tacticalTableRoot != null)
                tacticalTableRoot.SetActive(showTable);

            if (tacticalTableTransform != null)
            {
                bool expanded = currentLayout == OperationLayoutMode.COMMANDER_LAYOUT ||
                                currentLayout == OperationLayoutMode.RESEARCH_LAYOUT ||
                                tacticalMapExpanded;
                tacticalTableTransform.localScale = expanded ? new Vector3(0.88f, 0.88f, 0.88f) : new Vector3(0.52f, 0.52f, 0.52f);
            }

            if (optionalSidebarPanels != null)
            {
                foreach (var p in optionalSidebarPanels)
                    if (p != null) p.SetActive(!embeddedCommandVisible && !sidebarsCollapsed && !fullscreenCamera);
            }
        }

        public static string LayoutLabel(OperationLayoutMode mode)
        {
            switch (mode)
            {
                case OperationLayoutMode.PILOT_LAYOUT: return "PILOT";
                case OperationLayoutMode.COMMANDER_LAYOUT: return "COMMANDER";
                case OperationLayoutMode.HYBRID_LAYOUT: return "HYBRID";
                case OperationLayoutMode.ENGINEERING_LAYOUT: return "ENGINEERING";
                case OperationLayoutMode.MULTI_CAMERA_LAYOUT: return "MULTI-CAM";
                case OperationLayoutMode.RESEARCH_LAYOUT: return "RESEARCH";
                default: return mode.ToString();
            }
        }
    }
}
