using System.IO;
using UnityEditor;
using UnityEngine;
using VResQ.HMI;

/// <summary>
/// Generates crisp procedural 9-sliced chamfered sci-fi UI sprites, holographic visor reticle,
/// dark tactical radar standby texture, and glowing holodeck floor grid texture into
/// Assets/Resources/VResQStyle/ so both Editor scene builders and standalone builds render cleanly.
/// </summary>
public static class VResqStyleAssetGenerator
{
    public const string OutputDir = "Assets/Resources/VResQStyle";

    [MenuItem("V-ResQ/Regenerate Aether-Titanium Style Assets", false, 6)]
    public static void EnsureAllAssetsGenerated()
    {
        Directory.CreateDirectory(OutputDir);

        WriteSlicedChamferSprite("Aether_Panel_Chamfer.png", 128, 128, chamfer: 20, borderThickness: 2, borderGlow: 0.92f, topSheen: 0.14f, sliceBorder: new Vector4(26, 26, 26, 26));
        WriteSlicedChamferSprite("Aether_Card_Bevel.png", 128, 128, chamfer: 13, borderThickness: 2, borderGlow: 0.72f, topSheen: 0.10f, sliceBorder: new Vector4(20, 20, 20, 20));
        WriteSlicedChamferSprite("Aether_Button_Tech.png", 128, 64, chamfer: 10, borderThickness: 2, borderGlow: 0.96f, topSheen: 0.20f, sliceBorder: new Vector4(16, 12, 16, 12));
        WritePillSprite("Aether_Pill_Badge.png", 128, 48, borderThickness: 2, sliceBorder: new Vector4(22, 10, 22, 10));
        WriteVisorReticleSprite("Aether_Visor_Reticle.png", 512);
        WriteRadarStandbyTexture("Aether_Radar_Standby.png", 256);
        WriteHoloGridFloorTexture("Aether_HoloGrid_Floor.png", 512);

        AssetDatabase.Refresh();
        VResqCyberStyle.ClearCache();
        Debug.Log("[VRESQ_STYLE] Generated Aether-Titanium MK-VI sprites and textures in " + OutputDir);
    }

    private static void WriteSlicedChamferSprite(string fileName, int w, int h, int chamfer, int borderThickness, float borderGlow, float topSheen, Vector4 sliceBorder)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var pixels = new Color32[w * h];

        for (int y = 0; y < h; y++)
        {
            float vNorm = y / (float)(h - 1);
            for (int x = 0; x < w; x++)
            {
                int dx = Mathf.Min(x, w - 1 - x);
                int dy = Mathf.Min(y, h - 1 - y);
                int cornerSum = dx + dy;

                // Distance inside the chamfered octagon boundary (positive = inside)
                float distRect = Mathf.Min(dx, dy);
                float distChamfer = (cornerSum - chamfer) * 0.70710678f;
                float dist = Mathf.Min(distRect, distChamfer);

                if (dist < -0.5f)
                {
                    pixels[y * w + x] = new Color32(0, 0, 0, 0);
                    continue;
                }

                float aa = Mathf.Clamp01(dist + 0.5f);
                bool isBorder = dist < borderThickness;
                bool isInnerBevel = dist >= borderThickness && dist < borderThickness + 2.0f;

                float lum;
                float alpha;
                if (isBorder)
                {
                    // Crisp luminous rim that tints cleanly with Image.color while staying bright
                    lum = Mathf.Lerp(0.82f, 1.0f, vNorm) * borderGlow + 0.15f;
                    alpha = aa;
                }
                else
                {
                    // Smooth glass gradient (slightly brighter at top edge for tactile depth)
                    lum = 0.78f + vNorm * topSheen + (isInnerBevel ? 0.08f : 0f);
                    alpha = aa * 0.96f;
                }

                byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(lum * 255f), 0, 255);
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                pixels[y * w + x] = new Color32(c, c, c, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        SaveSpritePng(Path.Combine(OutputDir, fileName), tex, sliceBorder, isSprite: true);
        Object.DestroyImmediate(tex);
    }

    private static void WritePillSprite(string fileName, int w, int h, int borderThickness, Vector4 sliceBorder)
    {
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var pixels = new Color32[w * h];
        float r = (h - 2) * 0.5f;
        float cy = (h - 1) * 0.5f;
        float leftCx = r + 1f;
        float rightCx = w - 2f - r;

        for (int y = 0; y < h; y++)
        {
            float vNorm = y / (float)(h - 1);
            for (int x = 0; x < w; x++)
            {
                float cx = Mathf.Clamp(x, leftCx, rightCx);
                float d = r - Vector2.Distance(new Vector2(x, y), new Vector2(cx, cy));
                if (d < -0.5f)
                {
                    pixels[y * w + x] = new Color32(0, 0, 0, 0);
                    continue;
                }
                float aa = Mathf.Clamp01(d + 0.5f);
                float lum = d < borderThickness ? 1.0f : (0.82f + vNorm * 0.14f);
                byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(lum * 255f), 0, 255);
                byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(aa * 255f), 0, 255);
                pixels[y * w + x] = new Color32(c, c, c, a);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        SaveSpritePng(Path.Combine(OutputDir, fileName), tex, sliceBorder, isSprite: true);
        Object.DestroyImmediate(tex);
    }

    private static void WriteVisorReticleSprite(string fileName, int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        float c = (size - 1) * 0.5f;
        float outerR = size * 0.42f;
        float midR = size * 0.25f;
        float innerR = size * 0.075f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - c;
                float dy = y - c;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float angDeg = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                if (angDeg < 0f) angDeg += 360f;

                float a = 0f;
                bool amber = false;

                // Outer segmented tactical arcs (4 quadrants with 24 deg gaps around axes)
                float mod90 = angDeg % 90f;
                if (Mathf.Abs(dist - outerR) < 1.6f && mod90 > 14f && mod90 < 76f)
                    a = Mathf.Max(a, 0.42f * (1f - Mathf.Abs(dist - outerR) / 1.6f));

                // Fine degree ticks around outer ring every 15 deg
                float mod15 = Mathf.Min(angDeg % 15f, 15f - (angDeg % 15f));
                if (mod15 < 0.7f && dist >= outerR - 8f && dist <= outerR + 3f && mod90 > 12f && mod90 < 78f)
                    a = Mathf.Max(a, 0.48f);

                // Middle precision brackets (left & right arcs)
                bool sideArc = (angDeg > 148f && angDeg < 212f) || angDeg < 32f || angDeg > 328f;
                if (sideArc && Mathf.Abs(dist - midR) < 1.8f)
                {
                    a = Mathf.Max(a, 0.58f * (1f - Mathf.Abs(dist - midR) / 1.8f));
                }

                // Inner micro target ring (amber accents at top/bottom notches)
                if (Mathf.Abs(dist - innerR) < 1.4f && (mod90 > 20f && mod90 < 70f))
                {
                    a = Mathf.Max(a, 0.62f);
                    amber = true;
                }

                // Precision crosshair arms (with clean open center)
                if (Mathf.Abs(dy) < 1.3f && Mathf.Abs(dx) > 10f && Mathf.Abs(dx) < 38f)
                    a = Mathf.Max(a, 0.75f);
                if (Mathf.Abs(dx) < 1.3f && Mathf.Abs(dy) > 10f && Mathf.Abs(dy) < 34f)
                    a = Mathf.Max(a, 0.70f);
                // Center pinpoint dot
                if (dist < 2.6f)
                {
                    a = Mathf.Max(a, 0.85f);
                    amber = true;
                }

                if (a <= 0.01f)
                {
                    pixels[y * size + x] = new Color32(0, 0, 0, 0);
                }
                else
                {
                    Color col = amber ? new Color(1.0f, 0.68f, 0.22f, a) : new Color(0.22f, 0.92f, 1.0f, a);
                    pixels[y * size + x] = col;
                }
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        SaveSpritePng(Path.Combine(OutputDir, fileName), tex, Vector4.zero, isSprite: true);
        Object.DestroyImmediate(tex);
    }

    private static void WriteRadarStandbyTexture(string fileName, int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];
        float c = (size - 1) * 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - c;
                float dy = y - c;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float rNorm = dist / (size * 0.48f);

                Color col = new Color(0.020f, 0.036f, 0.064f, 1f);
                if (rNorm <= 1.0f)
                {
                    // Subtle radial radar glow + sweep cone
                    float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                    if (ang > 35f && ang < 90f)
                        col += new Color(0.02f, 0.14f, 0.18f, 0f) * ((ang - 35f) / 55f) * (1f - rNorm * 0.3f);

                    // Concentric range circles
                    foreach (float ring in new[] { 0.33f, 0.66f, 0.99f })
                    {
                        if (Mathf.Abs(rNorm - ring) < 0.014f)
                            col = Color.Lerp(col, new Color(0.14f, 0.78f, 0.92f, 1f), ring > 0.9f ? 0.75f : 0.38f);
                    }

                    // Axes + 45-degree diagonals
                    if (Mathf.Abs(dx) < 1f || Mathf.Abs(dy) < 1f)
                        col = Color.Lerp(col, new Color(0.14f, 0.70f, 0.85f, 1f), 0.32f);
                    else if (Mathf.Abs(Mathf.Abs(dx) - Mathf.Abs(dy)) < 1f)
                        col = Color.Lerp(col, new Color(0.10f, 0.45f, 0.60f, 1f), 0.22f);

                    // Center robot marker dot
                    if (dist < 4.5f)
                        col = new Color(1.0f, 0.68f, 0.18f, 1f);
                }

                pixels[y * size + x] = col;
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        SaveSpritePng(Path.Combine(OutputDir, fileName), tex, Vector4.zero, isSprite: false);
        Object.DestroyImmediate(tex);
    }

    private static void WriteHoloGridFloorTexture(string fileName, int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Color col = new Color(0.018f, 0.030f, 0.056f, 1f);
                bool majorX = x < 3 || x > size - 4;
                bool majorY = y < 3 || y > size - 4;
                bool minorX = (x % 64) < 2;
                bool minorY = (y % 64) < 2;

                if (majorX || majorY)
                    col = new Color(0.10f, 0.62f, 0.78f, 1f);
                else if (minorX || minorY)
                    col = new Color(0.04f, 0.16f, 0.26f, 1f);

                if ((x < 8 || x > size - 9) && (y < 8 || y > size - 9))
                    col = new Color(0.22f, 0.92f, 1.0f, 1f);

                pixels[y * size + x] = col;
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply();
        SaveSpritePng(Path.Combine(OutputDir, fileName), tex, Vector4.zero, isSprite: false, wrapRepeat: true);
        Object.DestroyImmediate(tex);
    }

    private static void SaveSpritePng(string assetPath, Texture2D tex, Vector4 sliceBorder, bool isSprite, bool wrapRepeat = false)
    {
        File.WriteAllBytes(assetPath, tex.EncodeToPNG());
        AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
        var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
        if (importer == null) return;
        importer.textureType = isSprite ? TextureImporterType.Sprite : TextureImporterType.Default;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = !isSprite;
        importer.filterMode = FilterMode.Bilinear;
        importer.wrapMode = wrapRepeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        if (isSprite)
        {
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = 100f;
            importer.spriteBorder = sliceBorder;
        }
        importer.SaveAndReimport();
    }
}
