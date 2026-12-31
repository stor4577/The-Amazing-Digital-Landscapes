using UnityEngine;

namespace AmazingDigitalLandscapes.Director
{
    /// <summary>
    /// Фабрика материалов под активный рендер-пайплайн.
    /// URP → "Universal Render Pipeline/Lit" (свойства _BaseColor / _BaseMap / _EmissionColor),
    /// иначе — HDRP Lit → Built-in Standard → Legacy Diffuse → Sprites/Default.
    /// Нужен, чтобы в URP объекты не оставались фиолетовыми (Built-in Standard там не работает).
    /// </summary>
    public static class DirectorMaterials
    {
        public const string GroundMaterialName = "Director_Ground_Checker";
        public const float GroundTiling = 20f;

        // «Цирковая» палитра пола: кремовый + алый + тёмная сетка.
        public static readonly Color CheckerLight = new Color(0.957f, 0.922f, 0.863f, 1f); // #F4EBDD
        public static readonly Color CheckerDark = new Color(0.757f, 0.071f, 0.122f, 1f);  // #C1121F
        public static readonly Color CheckerGrid = new Color(0.102f, 0.102f, 0.102f, 1f);  // #1A1A1A

        private static Shader _litShader;
        private static bool _litShaderResolved;

        /// <summary>Lit-шейдер активного пайплайна: URP Lit → HDRP Lit → Standard → Legacy Diffuse → Sprites/Default.</summary>
        public static Shader LitShader
        {
            get
            {
                if (_litShaderResolved) return _litShader;
                _litShaderResolved = true;

                _litShader = Shader.Find("Universal Render Pipeline/Lit");
                if (_litShader == null) _litShader = Shader.Find("HDRP/Lit");
                if (_litShader == null) _litShader = Shader.Find("Standard");
                if (_litShader == null) _litShader = Shader.Find("Legacy Shaders/Diffuse");
                if (_litShader == null) _litShader = Shader.Find("Sprites/Default");

                if (_litShader == null)
                {
                    Debug.LogError("[DirectorMaterials] Не найден ни один Lit-шейдер. Проверьте рендер-пайплайн (Built-in / URP).");
                }
                return _litShader;
            }
        }

        /// <summary>true, если активен URP (Lit-шейдер — Universal Render Pipeline/Lit).</summary>
        public static bool IsUniversalRenderPipeline
        {
            get
            {
                Shader shader = LitShader;
                return shader != null && shader.name.StartsWith("Universal Render Pipeline", System.StringComparison.Ordinal);
            }
        }

        /// <summary>Шейдеры Built-in, которые в URP рисуются фиолетовым (magenta).</summary>
        public static bool IsBuiltInShader(Shader shader)
        {
            if (shader == null) return true;
            string n = shader.name;
            return n == "Standard"
                || n == "Standard (Specular setup)"
                || n.StartsWith("Legacy Shaders/", System.StringComparison.Ordinal)
                || n == "Sprites/Default"
                || n == "Unlit/Color"
                || n == "Unlit/Texture"
                || n == "Unlit/Transparent";
        }

        /// <summary>Свежий материал под цвет: URP Lit (_BaseColor), Built-in Standard (_Color) и т.п.</summary>
        public static Material CreateColorMaterial(Color color, float emissionStrength)
        {
            Shader shader = LitShader;
            if (shader == null) return null;

            var material = new Material(shader) { name = "AI_Material" };

            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color); // URP
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);          // Built-in
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.65f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.65f);

            if (emissionStrength > 0f && material.HasProperty("_EmissionColor"))
            {
                material.EnableKeyword("_EMISSION");
                material.SetColor("_EmissionColor", color * emissionStrength);
            }

            return material;
        }

        /// <summary>Процедурная шахматная текстура (cells×cells клеток) в духе «Удивительного Цифрового Цирка».</summary>
        public static Texture2D CreateCheckerTexture(int size = 256, int cells = 2, int gridPixels = 4)
        {
            size = Mathf.Max(8, size);
            cells = Mathf.Clamp(cells, 1, 8);
            int cellSize = Mathf.Max(1, size / cells);

            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                int cellY = y / cellSize;
                int localY = y % cellSize;
                for (int x = 0; x < size; x++)
                {
                    int cellX = x / cellSize;
                    int localX = x % cellSize;

                    bool light = ((cellX + cellY) & 1) == 0;
                    Color c = light ? CheckerLight : CheckerDark;
                    if (localX < gridPixels || localY < gridPixels) c = CheckerGrid;

                    pixels[y * size + x] = c;
                }
            }

            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
            {
                name = "Director_Ground_Checker",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                anisoLevel = 8,
            };
            texture.SetPixels(pixels);
            texture.Apply(true, false);
            return texture;
        }

        /// <summary>Настраивает материал под шахматную текстуру (asset- или runtime-режим).</summary>
        public static void ConfigureCheckerMaterial(Material material, Texture texture)
        {
            if (material == null) return;

            var tiling = new Vector2(GroundTiling, GroundTiling);

            if (material.HasProperty("_BaseMap"))
            {
                material.SetTexture("_BaseMap", texture);
                material.SetTextureScale("_BaseMap", tiling);
            }
            if (material.HasProperty("_MainTex"))
            {
                material.SetTexture("_MainTex", texture);
                material.SetTextureScale("_MainTex", tiling);
            }

            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", Color.white);
            if (material.HasProperty("_Color")) material.SetColor("_Color", Color.white);
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.25f);
            if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", 0.25f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        }

        /// <summary>Runtime-материал пола с процедурной шахматной текстурой (URP Lit / Standard).</summary>
        public static Material CreateCheckerMaterial(Texture2D texture = null)
        {
            Shader shader = LitShader;
            if (shader == null) return null;

            if (texture == null) texture = CreateCheckerTexture();

            var material = new Material(shader) { name = GroundMaterialName };
            ConfigureCheckerMaterial(material, texture);
            return material;
        }
    }
}