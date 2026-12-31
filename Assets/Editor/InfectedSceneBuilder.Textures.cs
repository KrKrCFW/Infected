using System.IO;
using UnityEditor;
using UnityEngine;

namespace Infected.EditorTools
{
    /// <summary>
    /// Procedural surface textures for the generated school scene. Every rebuild rewrites deterministic
    /// PNGs under Assets/Generated/Textures and reimports them as repeat-wrapped uncompressed textures.
    /// No external art dependency: wall/floor/ceiling/wood/metal palettes live in code beside the generator.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        private const string TexturesFolder = "Assets/Generated/Textures";

        // ------------------------------------------------------------------ Noise helpers

        private static float TexHash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFF) / 65535f;
            }
        }

        private static float TexNoise(float x, float y, int seed)
        {
            return Mathf.PerlinNoise(x + seed * 17.13f, y + seed * 9.37f);
        }

        private static Color ClampColor(float r, float g, float b)
        {
            return new Color(Mathf.Clamp01(r), Mathf.Clamp01(g), Mathf.Clamp01(b), 1f);
        }

        // ------------------------------------------------------------------ Texture builder + importer

        private static Texture2D CreateGeneratedTexture(string fileName, int width, int height, System.Func<int, int, Color> pixel)
        {
            return CreateGeneratedTexture(fileName, width, height, pixel, false);
        }

        private static Texture2D CreateGeneratedTexture(string fileName, int width, int height, System.Func<int, int, Color> pixel, bool normalMap)
        {
            return CreateGeneratedTexture(fileName, width, height, pixel, normalMap, false);
        }

        private static Texture2D CreateGeneratedTexture(string fileName, int width, int height, System.Func<int, int, Color> pixel, bool normalMap, bool linear)
        {
            Directory.CreateDirectory(TexturesFolder);
            string assetPath = TexturesFolder + "/" + fileName + ".png";

            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false, linear);
            Color[] pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    pixels[y * width + x] = pixel(x, y);
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = normalMap ? TextureImporterType.NormalMap : TextureImporterType.Default;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.anisoLevel = 4;
                importer.mipmapEnabled = true;
                // Roughness/Metallic-gloss maps are data, not colour: decode linear so 0.5 really means 0.5.
                importer.sRGBTexture = !normalMap && !linear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.maxTextureSize = Mathf.Max(width, height);
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        /// <summary>
        /// Roughness packed into the Standard shader's Metallic-Gloss Alpha (gloss = 1 - roughness).
        /// Red channel carries the same value so the map can be inspected as a greyscale preview.
        /// Values are raw linear data and must be authored against 0 = rough, 1 = smooth.
        /// </summary>
        private static Texture2D CreateGeneratedRoughnessMap(string fileName, int width, int height,
            System.Func<int, int, float> gloss)
        {
            return CreateGeneratedTexture(fileName, width, height, (x, y) =>
            {
                float g = Mathf.Clamp01(gloss(x, y));
                return new Color(g, g, g, g);
            }, false, true);
        }

        /// <summary>
        /// Ambient-occlusion / grime darkening (1 = fully lit, 0 = occluded). Linear data, same RGBA layout
        /// as the roughness map so both share one import helper. Used to darken creases, grout, water stains
        /// and baseboard dirt so the flashlight reacts to real surface detail instead of flat plastic.
        /// </summary>
        private static Texture2D CreateGeneratedAOMap(string fileName, int width, int height,
            System.Func<int, int, float> ao)
        {
            return CreateGeneratedTexture(fileName, width, height, (x, y) =>
            {
                float a = Mathf.Clamp01(ao(x, y));
                return new Color(a, a, a, a);
            }, false, true);
        }

        /// <summary>
        /// Derives a tangent-space normal map from the albedo's luminance (Sobel on a wrapped grid).
        /// Gives flat procedural surfaces real PBR relief under the flashlight and room lights.
        /// </summary>
        private static Texture2D CreateGeneratedNormalMap(string fileName, int width, int height,
            System.Func<int, int, Color> albedo, float strength)
        {
            float Lum(int x, int y)
            {
                int wx = ((x % width) + width) % width;
                int wy = ((y % height) + height) % height;
                Color c = albedo(wx, wy);
                return c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
            }

            return CreateGeneratedTexture(fileName, width, height, (x, y) =>
            {
                float dx = (Lum(x + 1, y - 1) + 2f * Lum(x + 1, y) + Lum(x + 1, y + 1))
                         - (Lum(x - 1, y - 1) + 2f * Lum(x - 1, y) + Lum(x - 1, y + 1));
                float dy = (Lum(x - 1, y + 1) + 2f * Lum(x, y + 1) + Lum(x + 1, y + 1))
                         - (Lum(x - 1, y - 1) + 2f * Lum(x, y - 1) + Lum(x + 1, y - 1));
                Vector3 n = new Vector3(-dx * strength, -dy * strength, 1f).normalized;
                return new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
            }, true);
        }

        // ------------------------------------------------------------------ Palettes

        private static Color FloorPixel(int x, int y)
        {
            const int tile = 128;
            int tx = x / tile, ty = y / tile;
            int lx = x % tile, ly = y % tile;
            bool light = ((tx + ty) & 1) == 0;

            Color baseCol = light ? new Color(0.43f, 0.40f, 0.34f) : new Color(0.255f, 0.265f, 0.255f);
            float tileVar = (TexHash(tx, ty, 3) - 0.5f) * 0.05f;
            baseCol.r += tileVar;
            baseCol.g += tileVar;
            baseCol.b += tileVar;

            float speck = (TexNoise(x * 0.35f, y * 0.35f, 11) - 0.5f) * 0.08f + (TexHash(x, y, 5) - 0.5f) * 0.035f;
            float grime = Mathf.Clamp01((TexNoise(x * 0.02f, y * 0.02f, 21) - 0.55f) * 1.6f);
            float scuff = TexNoise(x * 0.012f + y * 0.02f, y * 0.07f, 33);

            Color c = new Color(baseCol.r + speck, baseCol.g + speck, baseCol.b + speck, 1f);
            c = Color.Lerp(c, new Color(0.17f, 0.15f, 0.12f), grime * 0.32f);
            if (scuff > 0.72f) c = Color.Lerp(c, c * 0.6f, Mathf.Clamp01((scuff - 0.72f) * 4f));

            if (lx < 3 || ly < 3 || lx > tile - 4 || ly > tile - 4)
            {
                c = Color.Lerp(c, new Color(0.09f, 0.09f, 0.08f), 0.82f);
            }
            c.a = 1f;
            return c;
        }

        private static Color CeilingPixel(int x, int y)
        {
            const int panel = 256;
            int tx = x / panel, ty = y / panel;
            int lx = x % panel, ly = y % panel;

            float tileVar = (TexHash(tx, ty, 7) - 0.5f) * 0.05f;
            float mottle = (TexNoise(x * 0.04f, y * 0.04f, 5) - 0.5f) * 0.06f;
            Color c = new Color(0.50f + tileVar + mottle, 0.49f + tileVar + mottle, 0.44f + tileVar + mottle, 1f);

            // Acoustic pinholes: 2x2 px speckle.
            if (TexHash(x / 2, y / 2, 9) > 0.935f) c *= 0.80f;

            // Old water stains creeping in from panel corners.
            float stain = TexNoise(x * 0.008f, y * 0.008f, 13);
            if (stain > 0.62f)
            {
                c = Color.Lerp(c, new Color(0.35f, 0.29f, 0.19f), Mathf.Clamp01((stain - 0.62f) * 1.3f) * 0.45f);
            }

            if (lx < 4 || ly < 4 || lx > panel - 5 || ly > panel - 5)
            {
                c = Color.Lerp(c, new Color(0.13f, 0.13f, 0.12f), 0.82f);
            }
            c.a = 1f;
            return c;
        }

        private static Color UpperPlasterPixel(int x, int y, float width, float height)
        {
            float v = y / (height - 1f);
            float mottle = (TexNoise(x * 0.03f, y * 0.03f, 4) - 0.5f) * 0.11f;
            float streakNoise = TexNoise(x * 0.10f, y * 0.012f, 12);
            float streak = Mathf.Clamp01((streakNoise - 0.60f) * 2.0f);
            float dampTop = Mathf.Clamp01((v - 0.84f) / 0.16f) * Mathf.Clamp01(TexNoise(x * 0.02f, y * 0.01f, 17) * 1.4f);

            float r = 0.585f + mottle;
            float g = 0.60f + mottle;
            float b = 0.52f + mottle;
            r -= streak * 0.09f;
            g -= streak * 0.085f;
            b -= streak * 0.075f;
            r = Mathf.Lerp(r, 0.42f, dampTop * 0.5f);
            g = Mathf.Lerp(g, 0.43f, dampTop * 0.5f);
            b = Mathf.Lerp(b, 0.36f, dampTop * 0.5f);
            return ClampColor(r, g, b);
        }

        private static Color WallPixel(int x, int y)
        {
            const int size = 512;
            float v = y / (size - 1f);

            if (v > 0.398f) return UpperPlasterPixel(x, y, size, size);

            if (v > 0.365f)
            {
                // Chair rail band separating wainscot and plaster.
                float h = (v - 0.365f) / 0.033f;
                float sheen = h > 0.82f ? 0.08f : 0f;
                return ClampColor(0.24f + sheen, 0.17f + sheen, 0.11f + sheen * 0.7f);
            }

            // Lower wainscot: dark institutional teal board with vertical grooves.
            float boardVar = (TexHash(x / 32, 0, 19) - 0.5f) * 0.025f;
            float wear = (TexNoise(x * 0.05f, y * 0.05f, 23) - 0.5f) * 0.05f;
            float r2 = 0.18f + boardVar + wear;
            float g2 = 0.29f + boardVar + wear;
            float b2 = 0.265f + boardVar + wear;
            if ((x % 32) < 2) { r2 *= 0.68f; g2 *= 0.68f; b2 *= 0.68f; }
            if (v < 0.035f) { r2 *= 0.75f; g2 *= 0.75f; b2 *= 0.75f; }
            return ClampColor(r2, g2, b2);
        }

        private static Color WallUpperPixel(int x, int y)
        {
            const int size = 256;
            return UpperPlasterPixel(x, y, size, size);
        }

        private static Color WoodPixel(int x, int y)
        {
            float wave = TexNoise(x * 0.012f, y * 0.03f, 5) * 3.5f;
            float grain = Mathf.Sin((y * 0.11f + wave) * Mathf.PI * 2f) * 0.5f + 0.5f;
            float fine = TexNoise(x * 0.01f, y * 0.35f, 8);
            float factor = 0.70f + grain * 0.18f + fine * 0.20f;
            float streak = TexHash(0, y / 2, 15) > 0.9f ? 0.88f : 1f;
            return ClampColor(0.34f * factor * streak, 0.21f * factor * streak, 0.115f * factor * streak);
        }

        private static Color MetalPixel(int x, int y)
        {
            float brushed = (TexNoise(x * 0.005f, y * 0.6f, 3) - 0.5f) * 0.12f;
            float fine = (TexHash(x, y, 29) - 0.5f) * 0.03f;
            return ClampColor(0.40f + brushed + fine, 0.43f + brushed + fine, 0.47f + brushed + fine);
        }

        // ------------------------------------------------------------------ Gloss (Metallic-Gloss Alpha) recipes
        // Gloss = 1 - roughness; 0 = dead rough, 1 = mirror. PBR variation makes the flashlight falloff
        // read as real surfaces (damp glossy tiles vs scuffed dry wood) instead of a uniform plastic sheen.

        private static float FloorGloss(int x, int y)
        {
            const int tile = 128;
            int tx = x / tile, ty = y / tile;
            int lx = x % tile, ly = y % tile;
            // Vinyl tiles stay moderately glossy in the clean middle but turn dull along grout and scuffs.
            float baseGloss = 0.42f;
            float damp = Mathf.Clamp01((TexNoise(x * 0.03f, y * 0.03f, 51) - 0.68f) * 2.2f);
            float scuff = TexNoise(x * 0.012f + y * 0.02f, y * 0.07f, 33);
            float worn = Mathf.Clamp01((scuff - 0.72f) * 3.0f);
            bool seam = lx < 3 || ly < 3 || lx > tile - 4 || ly > tile - 4;
            // Grime + worn patches eat gloss; water leaves a slightly reflective residue.
            float grime = Mathf.Clamp01((TexNoise(x * 0.02f, y * 0.02f, 21) - 0.55f) * 1.6f);
            float gloss = baseGloss + damp * 0.22f - grime * 0.30f - worn * 0.34f;
            if (seam) gloss -= 0.18f;
            return gloss;
        }

        private static float CeilingGloss(int x, int y)
        {
            const int panel = 256;
            int lx = x % panel, ly = y % panel;
            // Acoustic tiles are flat and matte; the grid seams and water stains are duller still.
            float gloss = 0.08f;
            bool seam = lx < 4 || ly < 4 || lx > panel - 5 || ly > panel - 5;
            if (seam) gloss -= 0.04f;
            float stain = TexNoise(x * 0.008f, y * 0.008f, 13);
            if (stain > 0.62f) gloss -= 0.03f * Mathf.Clamp01((stain - 0.62f) * 1.3f);
            return gloss;
        }

        private static float WallGloss(int x, int y)
        {
            const int size = 512;
            float v = y / (size - 1f);
            // Upper plaster dries matte; wainscot paint is a touch sheenier; the chair-rail band catches a sheen.
            float plaster = 0.14f - Mathf.Clamp01((TexNoise(x * 0.03f, y * 0.03f, 4) - 0.5f) * 1.4f) * 0.06f;
            if (v <= 0.365f) return 0.26f;                       // wainscot paint
            if (v <= 0.398f) return 0.42f;                       // chair-rail band sheen
            return plaster;
        }

        private static float WallUpperGloss(int x, int y)
        {
            const int size = 256;
            float v = y / (size - 1f);
            float plaster = 0.14f - Mathf.Clamp01((TexNoise(x * 0.03f, y * 0.03f, 4) - 0.5f) * 1.4f) * 0.06f;
            float damp = Mathf.Clamp01((v - 0.84f) / 0.16f);
            if (damp > 0f) plaster = Mathf.Lerp(plaster, 0.10f, damp * Mathf.Clamp01(TexNoise(x * 0.02f, y * 0.01f, 17) * 1.4f));
            return plaster;
        }

        private static float WoodGloss(int x, int y)
        {
            // Worn floorboards / furniture: polished grain between scuffs, dead-dull along wear and knots.
            float grain = Mathf.Clamp01((TexNoise(x * 0.01f, y * 0.35f, 8) - 0.42f) * 1.5f);
            float wear = Mathf.Clamp01((TexHash(x / 6, y / 6, 61) - 0.86f) * 4.0f);
            return Mathf.Lerp(0.20f, 0.52f, grain) - wear * 0.22f;
        }

        private static float MetalGloss(int x, int y)
        {
            // Brushed metal stays glossy along the brush but catches a rough sheen across it.
            float brush = Mathf.Clamp01((TexNoise(x * 0.005f, y * 0.6f, 3) - 0.42f) * 1.4f);
            float scuff = Mathf.Clamp01((TexHash(x / 4, y / 4, 71) - 0.9f) * 6.0f);
            return Mathf.Lerp(0.34f, 0.86f, brush) - scuff * 0.30f;
        }

        // ------------------------------------------------------------------ AO / grime darkening recipes
        // 1 = fully lit, 0 = occluded. Kept subtle: creases, grout lines, mortar seams, baseboard dirt,
        // scuffed locker edges and ceiling grid lines get a grounded darkening that the light reacts to.

        private static float FloorAO(int x, int y)
        {
            const int tile = 128;
            int lx = x % tile, ly = y % tile;
            bool seam = lx < 3 || ly < 3 || lx > tile - 4 || ly > tile - 4;
            float grime = Mathf.Clamp01((TexNoise(x * 0.02f, y * 0.02f, 21) - 0.52f) * 1.6f);
            float ao = 1f - (seam ? 0.30f : 0f) - grime * 0.18f;
            return ao;
        }

        private static float CeilingAO(int x, int y)
        {
            const int panel = 256;
            int lx = x % panel, ly = y % panel;
            bool seam = lx < 4 || ly < 4 || lx > panel - 5 || ly > panel - 5;
            float stain = TexNoise(x * 0.008f, y * 0.008f, 13);
            float ao = 1f - (seam ? 0.28f : 0f);
            if (stain > 0.62f) ao -= 0.12f * Mathf.Clamp01((stain - 0.62f) * 1.3f);
            return ao;
        }

        private static float WallAO(int x, int y)
        {
            const int size = 512;
            float v = y / (size - 1f);
            // Baseboard dirt at the floor line, grime creeping up from the skirting, damp shadow near the ceiling.
            float ao = 1f;
            if (v < 0.035f) ao -= 0.30f * (1f - v / 0.035f);
            if (v < 0.10f) ao -= 0.10f * Mathf.Clamp01(TexNoise(x * 0.05f, y * 0.05f, 23) * 1.6f);
            if (v > 0.84f) ao -= 0.12f * ((v - 0.84f) / 0.16f);
            // Vertical groove lines in the wainscot carry contact shadow.
            if (v <= 0.365f && (x % 32) < 2) ao -= 0.14f;
            return ao;
        }

        private static float WallUpperAO(int x, int y)
        {
            const int size = 256;
            float v = y / (size - 1f);
            float ao = 1f;
            if (v < 0.035f) ao -= 0.28f * (1f - v / 0.035f);
            if (v > 0.84f) ao -= 0.14f * ((v - 0.84f) / 0.16f);
            return ao;
        }

        private static float WoodAO(int x, int y)
        {
            float grain = TexNoise(x * 0.01f, y * 0.35f, 8);
            float ao = 1f - Mathf.Clamp01((grain - 0.68f) * 2.0f) * 0.12f;
            return ao;
        }

        private static float MetalAO(int x, int y)
        {
            float scuff = Mathf.Clamp01((TexHash(x / 3, y / 3, 91) - 0.92f) * 6.0f);
            return 1f - scuff * 0.20f;
        }

        // ------------------------------------------------------------------ Material texture set

        private void LoadGeneratedSurfaceTextures(out Texture2D floor, out Texture2D ceiling, out Texture2D wall,
            out Texture2D wallUpper, out Texture2D wood, out Texture2D metal,
            out Texture2D floorN, out Texture2D ceilingN, out Texture2D wallN,
            out Texture2D wallUpperN, out Texture2D woodN, out Texture2D metalN)
        {
            floor = CreateGeneratedTexture("FloorTiles", 512, 512, FloorPixel);
            ceiling = CreateGeneratedTexture("CeilingTiles", 512, 512, CeilingPixel);
            wall = CreateGeneratedTexture("WallPlaster", 512, 512, WallPixel);
            wallUpper = CreateGeneratedTexture("WallPlasterUpper", 256, 256, WallUpperPixel);
            wood = CreateGeneratedTexture("WoodGrain", 256, 256, WoodPixel);
            metal = CreateGeneratedTexture("MetalBrushed", 256, 256, MetalPixel);

            // Matching PBR normal maps: grout/tiles, acoustic perforation, plaster trowel, grain, brushed metal.
            floorN = CreateGeneratedNormalMap("FloorTiles_N", 512, 512, FloorPixel, 2.4f);
            ceilingN = CreateGeneratedNormalMap("CeilingTiles_N", 512, 512, CeilingPixel, 1.8f);
            wallN = CreateGeneratedNormalMap("WallPlaster_N", 512, 512, WallPixel, 1.4f);
            wallUpperN = CreateGeneratedNormalMap("WallPlasterUpper_N", 256, 256, WallUpperPixel, 1.2f);
            woodN = CreateGeneratedNormalMap("WoodGrain_N", 256, 256, WoodPixel, 2.0f);
            metalN = CreateGeneratedNormalMap("MetalBrushed_N", 256, 256, MetalPixel, 1.6f);
        }

        // ------------------------------------------------------------------ PBR gloss (Metallic-Gloss Alpha) + AO

        /// <summary>
        /// Phase 2 PBR polish: separate Metallic-Gloss Alpha (roughness) and AO/grime maps per surface.
        /// Both are linear RGBA data, laid out so the Standard shader reads them directly. Same signature
        /// shape as the albedo loader so the material factory can consume them in one pass.
        /// </summary>
        private void LoadGeneratedPBRSurfaceMaps(out Texture2D floorG, out Texture2D ceilingG, out Texture2D wallG,
            out Texture2D wallUpperG, out Texture2D woodG, out Texture2D metalG,
            out Texture2D floorAO, out Texture2D ceilingAO, out Texture2D wallAO,
            out Texture2D wallUpperAO, out Texture2D woodAO, out Texture2D metalAO)
        {
            floorG = CreateGeneratedRoughnessMap("FloorTiles_G", 512, 512, FloorGloss);
            ceilingG = CreateGeneratedRoughnessMap("CeilingTiles_G", 512, 512, CeilingGloss);
            wallG = CreateGeneratedRoughnessMap("WallPlaster_G", 512, 512, WallGloss);
            wallUpperG = CreateGeneratedRoughnessMap("WallPlasterUpper_G", 256, 256, WallUpperGloss);
            woodG = CreateGeneratedRoughnessMap("WoodGrain_G", 256, 256, WoodGloss);
            metalG = CreateGeneratedRoughnessMap("MetalBrushed_G", 256, 256, MetalGloss);

            floorAO = CreateGeneratedAOMap("FloorTiles_AO", 512, 512, FloorAO);
            ceilingAO = CreateGeneratedAOMap("CeilingTiles_AO", 512, 512, CeilingAO);
            wallAO = CreateGeneratedAOMap("WallPlaster_AO", 512, 512, WallAO);
            wallUpperAO = CreateGeneratedAOMap("WallPlasterUpper_AO", 256, 256, WallUpperAO);
            woodAO = CreateGeneratedAOMap("WoodGrain_AO", 256, 256, WoodAO);
            metalAO = CreateGeneratedAOMap("MetalBrushed_AO", 256, 256, MetalAO);
        }
    }
}
