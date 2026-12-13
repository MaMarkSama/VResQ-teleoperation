using UnityEngine;
using UnityEngine.UI;

namespace VResQ.HMI
{
    /// <summary>
    /// Aether-Titanium MK-VI Unified Visual Design System for V-ResQ Unity Operator Cockpit.
    /// Provides a single consistent palette and cached 9-sliced sci-fi chamfered sprites across
    /// Editor scene builders and runtime panels (Desktop & VR).
    /// </summary>
    public static class VResqCyberStyle
    {
        // Core Aether-Titanium Palette
        public static readonly Color BgCarbon = new Color(0.024f, 0.036f, 0.068f, 0.93f);
        public static readonly Color BgCarbonSolid = new Color(0.022f, 0.034f, 0.064f, 1.00f);
        public static readonly Color BgCard = new Color(0.048f, 0.074f, 0.132f, 0.95f);
        public static readonly Color BgCardElevated = new Color(0.068f, 0.106f, 0.180f, 0.96f);
        public static readonly Color BgOled = new Color(0.012f, 0.024f, 0.044f, 0.98f);

        public static readonly Color AccentIce = new Color(0.17f, 0.91f, 1.00f, 1.00f);
        public static readonly Color AccentIceSoft = new Color(0.17f, 0.85f, 0.98f, 0.55f);
        public static readonly Color AccentAmber = new Color(1.00f, 0.62f, 0.16f, 1.00f);
        public static readonly Color AccentEmerald = new Color(0.04f, 0.96f, 0.62f, 1.00f);
        public static readonly Color AccentCrimson = new Color(1.00f, 0.18f, 0.30f, 1.00f);

        public static readonly Color BtnBase = new Color(0.065f, 0.118f, 0.205f, 0.96f);
        public static readonly Color BtnCyan = new Color(0.030f, 0.340f, 0.460f, 0.98f);
        public static readonly Color BtnEmerald = new Color(0.035f, 0.390f, 0.265f, 0.98f);
        public static readonly Color BtnAmber = new Color(0.460f, 0.270f, 0.045f, 0.98f);
        public static readonly Color BtnCrimson = new Color(0.680f, 0.075f, 0.150f, 0.98f);

        public static readonly Color TextPrimary = new Color(0.94f, 0.97f, 1.00f, 1.00f);
        public static readonly Color TextMuted = new Color(0.56f, 0.69f, 0.84f, 1.00f);
        public static readonly Color Hairline = new Color(0.16f, 0.32f, 0.48f, 0.72f);

        private static Sprite _panelChamfer;
        private static Sprite _cardBevel;
        private static Sprite _buttonTech;
        private static Sprite _pillBadge;
        private static Sprite _visorReticle;
        private static Texture2D _radarStandby;
        private static Texture2D _holoGridFloor;

        public static Sprite PanelChamfer => _panelChamfer != null ? _panelChamfer : (_panelChamfer = Resources.Load<Sprite>("VResQStyle/Aether_Panel_Chamfer"));
        public static Sprite CardBevel => _cardBevel != null ? _cardBevel : (_cardBevel = Resources.Load<Sprite>("VResQStyle/Aether_Card_Bevel"));
        public static Sprite ButtonTech => _buttonTech != null ? _buttonTech : (_buttonTech = Resources.Load<Sprite>("VResQStyle/Aether_Button_Tech"));
        public static Sprite PillBadge => _pillBadge != null ? _pillBadge : (_pillBadge = Resources.Load<Sprite>("VResQStyle/Aether_Pill_Badge"));
        public static Sprite VisorReticle => _visorReticle != null ? _visorReticle : (_visorReticle = Resources.Load<Sprite>("VResQStyle/Aether_Visor_Reticle"));
        public static Texture2D RadarStandby => _radarStandby != null ? _radarStandby : (_radarStandby = Resources.Load<Texture2D>("VResQStyle/Aether_Radar_Standby"));
        public static Texture2D HoloGridFloor => _holoGridFloor != null ? _holoGridFloor : (_holoGridFloor = Resources.Load<Texture2D>("VResQStyle/Aether_HoloGrid_Floor"));

        public static void ClearCache()
        {
            _panelChamfer = null;
            _cardBevel = null;
            _buttonTech = null;
            _pillBadge = null;
            _visorReticle = null;
            _radarStandby = null;
            _holoGridFloor = null;
        }

        public static void ApplySliced(Image img, Sprite sprite, Color tint)
        {
            if (img == null) return;
            if (sprite != null)
            {
                img.sprite = sprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 1f;
            }
            img.color = tint;
        }

        public static void ApplyPanel(Image img, Color? tint = null) => ApplySliced(img, PanelChamfer, tint ?? BgCarbon);
        public static void ApplyCard(Image img, Color? tint = null) => ApplySliced(img, CardBevel, tint ?? BgCard);
        public static void ApplyButton(Image img, Color? tint = null) => ApplySliced(img, ButtonTech, tint ?? BtnBase);
        public static void ApplyPill(Image img, Color? tint = null) => ApplySliced(img, PillBadge, tint ?? BgCardElevated);
    }
}
