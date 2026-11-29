using System;
using System.Collections.Generic;
using UnityEngine;

namespace BalkanBlock.World
{
    public sealed class MaterialPalette
    {
        private readonly Dictionary<VoxelMaterial, Material> materials = new Dictionary<VoxelMaterial, Material>();

        public Material Get(VoxelMaterial key)
        {
            if (materials.TryGetValue(key, out Material material))
            {
                return material;
            }

            material = CreatePbrMaterial(key) ?? CreateFallbackMaterial(key);
            materials[key] = material;
            return material;
        }

        private static string GetTextureSet(VoxelMaterial key)
        {
            return key switch
            {
                VoxelMaterial.Asphalt => "Asphalt033",
                VoxelMaterial.Stone => "Concrete034",
                VoxelMaterial.Brick => "Bricks097",
                VoxelMaterial.Plaster => "Plaster001",
                VoxelMaterial.Roof => "RoofingTiles013A",
                VoxelMaterial.Grass or VoxelMaterial.Leaf => "Grass004",
                VoxelMaterial.Wood => "Wood098",
                VoxelMaterial.Metal => "Metal064",
                VoxelMaterial.FabricRed => "Fabric085",
                VoxelMaterial.FabricTeal => "Fabric084",
                _ => null
            };
        }

        private static Material CreatePbrMaterial(VoxelMaterial key)
        {
            string textureSet = GetTextureSet(key);
            if (string.IsNullOrEmpty(textureSet))
            {
                return null;
            }

            string path = $"Textures/PBR/{textureSet}";
            Texture2D albedo = Resources.Load<Texture2D>($"{path}_Albedo");
            Texture2D normal = Resources.Load<Texture2D>($"{path}_Normal");
            Texture2D metallicGloss = Resources.Load<Texture2D>($"{path}_MetallicGloss");
            if (albedo == null || normal == null || metallicGloss == null)
            {
                return null;
            }

            Material material = CreateBaseMaterial(key);
            material.mainTexture = albedo;
            material.SetTexture("_BumpMap", normal);
            material.SetTexture("_MetallicGlossMap", metallicGloss);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICGLOSSMAP");
            material.SetFloat("_BumpScale", GetNormalStrength(key));
            material.SetFloat("_Metallic", key == VoxelMaterial.Metal ? 0.78f : 0f);
            material.SetFloat("_Glossiness", key == VoxelMaterial.Metal ? 0.28f : 0.08f);

            if (key == VoxelMaterial.Leaf)
            {
                material.SetColor("_Color", new Color(0.72f, 1f, 0.72f));
            }
            else if (key == VoxelMaterial.FabricTeal)
            {
                material.SetColor("_Color", new Color(0.62f, 1.16f, 1.04f));
            }

            return material;
        }

        private static float GetNormalStrength(VoxelMaterial key)
        {
            return key switch
            {
                VoxelMaterial.Asphalt => 0.58f,
                VoxelMaterial.Stone => 0.38f,
                VoxelMaterial.Brick => 0.72f,
                VoxelMaterial.Plaster => 0.32f,
                VoxelMaterial.Roof => 0.78f,
                VoxelMaterial.Grass => 0.48f,
                VoxelMaterial.Leaf => 0.42f,
                VoxelMaterial.Wood => 0.44f,
                VoxelMaterial.Metal => 0.34f,
                VoxelMaterial.FabricRed or VoxelMaterial.FabricTeal => 0.28f,
                _ => 0.35f
            };
        }

        private static Material CreateBaseMaterial(VoxelMaterial key)
        {
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Resources.Load<Material>("BalkanBlockDefaultLit")?.shader;
            }

            return new Material(shader)
            {
                name = $"BB_{key}",
                hideFlags = HideFlags.HideAndDontSave,
                enableInstancing = true
            };
        }

        private static Material CreateFallbackMaterial(VoxelMaterial key)
        {
            Color color = key switch
            {
                VoxelMaterial.Asphalt => new Color(0.17f, 0.20f, 0.23f),
                VoxelMaterial.Stone => new Color(0.55f, 0.55f, 0.50f),
                VoxelMaterial.Brick => new Color(0.62f, 0.28f, 0.20f),
                VoxelMaterial.Plaster => new Color(0.82f, 0.76f, 0.60f),
                VoxelMaterial.Roof => new Color(0.38f, 0.20f, 0.17f),
                VoxelMaterial.Grass => new Color(0.25f, 0.43f, 0.23f),
                VoxelMaterial.Wood => new Color(0.45f, 0.28f, 0.14f),
                VoxelMaterial.Water => new Color(0.12f, 0.53f, 0.68f),
                VoxelMaterial.Metal => new Color(0.20f, 0.42f, 0.45f),
                VoxelMaterial.Glass => new Color(0.32f, 0.67f, 0.78f),
                VoxelMaterial.Gold => new Color(0.95f, 0.66f, 0.12f),
                VoxelMaterial.Leaf => new Color(0.18f, 0.38f, 0.20f),
                VoxelMaterial.FabricRed => new Color(0.74f, 0.18f, 0.16f),
                VoxelMaterial.FabricTeal => new Color(0.12f, 0.58f, 0.53f),
                _ => Color.white
            };

            Material material = CreateBaseMaterial(key);
            material.color = Color.white;
            material.mainTexture = CreatePixelTexture(key, color);
            material.enableInstancing = true;

            if (key == VoxelMaterial.Water)
            {
                material.SetFloat("_Glossiness", 0.88f);
                material.SetColor("_Color", new Color(0.75f, 0.92f, 1f, 0.82f));
                material.SetFloat("_Mode", 3f);
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.renderQueue = 3000;
                material.EnableKeyword("_ALPHABLEND_ON");
            }
            else if (key == VoxelMaterial.Gold)
            {
                material.SetFloat("_Metallic", 0.65f);
                material.SetFloat("_Glossiness", 0.62f);
            }
            else if (key == VoxelMaterial.Glass)
            {
                material.SetFloat("_Glossiness", 0.82f);
                material.SetColor("_Color", new Color(0.72f, 0.9f, 1f, 0.34f));
                material.SetFloat("_Mode", 3f);
                material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetInt("_ZWrite", 0);
                material.renderQueue = 3000;
                material.EnableKeyword("_ALPHABLEND_ON");
            }
            else
            {
                material.SetFloat("_Glossiness", key == VoxelMaterial.Metal ? 0.48f : 0.12f);
            }

            return material;
        }

        private static Texture2D CreatePixelTexture(VoxelMaterial key, Color baseColor)
        {
            const int size = 64;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = $"BB_Surface_{key}",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 4,
                hideFlags = HideFlags.HideAndDontSave
            };

            int seed = 3100 + (int)key * 97;
            System.Random random = new System.Random(seed);
            Color[] pixels = new Color[size * size];
            float variation = key == VoxelMaterial.Asphalt ? 0.07f : 0.04f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float noise = ((float)random.NextDouble() - 0.5f) * 2f * variation;
                    float shade = 1f + noise;
                    Color pixel = new Color(baseColor.r * shade, baseColor.g * shade, baseColor.b * shade, 1f);
                    switch (key)
                    {
                        case VoxelMaterial.Brick:
                        {
                            int row = y / 8;
                            int shifted = x + (row % 2) * 8;
                            bool mortar = y % 8 == 0 || shifted % 16 == 0;
                            float brick = Hash(shifted / 16, row, seed);
                            pixel = mortar ? new Color(0.36f, 0.31f, 0.27f) : pixel * (0.86f + brick * 0.22f);
                            break;
                        }
                        case VoxelMaterial.Stone:
                        {
                            int row = y / 16;
                            int shifted = x + (row % 2) * 8;
                            bool mortar = y % 16 == 0 || shifted % 16 == 0;
                            float block = Hash(shifted / 16, row, seed);
                            pixel = mortar ? pixel * 0.58f : pixel * (0.88f + block * 0.18f);
                            break;
                        }
                        case VoxelMaterial.Roof:
                        {
                            int row = y / 8;
                            int shifted = x + (row % 2) * 4;
                            bool seam = y % 8 == 0 || shifted % 8 == 0;
                            float tile = Hash(shifted / 8, row, seed);
                            pixel = seam ? pixel * 0.55f : pixel * (0.86f + tile * 0.24f);
                            break;
                        }
                        case VoxelMaterial.Wood:
                        {
                            float grain = Mathf.Sin(x * 0.72f + Mathf.Sin(y * 0.09f) * 2.4f);
                            float streak = Hash(x / 3, y / 12, seed);
                            pixel *= 0.88f + grain * 0.05f + streak * 0.12f;
                            break;
                        }
                        case VoxelMaterial.Asphalt:
                        {
                            float aggregate = Hash(x, y, seed);
                            pixel *= 0.9f + aggregate * 0.16f;
                            break;
                        }
                        case VoxelMaterial.Grass:
                        case VoxelMaterial.Leaf:
                        {
                            float blade = Hash(x, y, seed);
                            pixel *= 0.82f + blade * 0.3f;
                            if (blade > 0.93f)
                            {
                                pixel *= 1.12f;
                            }
                            break;
                        }
                        case VoxelMaterial.Metal:
                        {
                            float brush = Mathf.Sin(y * 1.7f) * 0.025f;
                            pixel *= 0.96f + brush;
                            break;
                        }
                        case VoxelMaterial.FabricRed:
                        case VoxelMaterial.FabricTeal:
                        {
                            bool weave = (x % 3 == 0) != (y % 3 == 0);
                            pixel *= weave ? 0.9f : 1.04f;
                            break;
                        }
                        case VoxelMaterial.Water:
                        {
                            float wave = Mathf.Sin(x * 0.34f + y * 0.17f) * 0.04f;
                            pixel *= 0.96f + wave;
                            break;
                        }
                    }

                    pixels[y * size + x] = pixel;
                }
            }

            if (key == VoxelMaterial.Asphalt || key == VoxelMaterial.Plaster || key == VoxelMaterial.Stone)
            {
                int cracks = key == VoxelMaterial.Asphalt ? 7 : 3;
                for (int crack = 0; crack < cracks; crack++)
                {
                    int x = random.Next(4, size - 4);
                    int y = random.Next(2, size - 8);
                    int length = random.Next(5, 15);
                    for (int step = 0; step < length && y < size; step++)
                    {
                        pixels[y * size + Mathf.Clamp(x, 0, size - 1)] *= key == VoxelMaterial.Asphalt ? 0.52f : 0.72f;
                        x += random.Next(-1, 2);
                        y++;
                    }
                }
            }

            texture.SetPixels(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static float Hash(int x, int y, int seed)
        {
            float value = Mathf.Sin(x * 127.1f + y * 311.7f + seed * 0.173f) * 43758.5453f;
            return value - Mathf.Floor(value);
        }
    }
}
