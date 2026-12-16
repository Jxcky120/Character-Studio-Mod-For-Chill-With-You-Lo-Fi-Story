using System;
using System.Collections.Generic;
using UniGLTF;
using UnityEngine;
using UnityEngine.Rendering;

namespace CharacterStudio
{
    // Use shaders already available in the player. MToon outlines/shading require a shader bundle.
    internal sealed class VrmGameMaterials : IMaterialDescriptorGenerator
    {
        private readonly VRM.glTF_VRM_extensions _vrm;
        private readonly Shader _shader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Unlit/Texture") ?? Shader.Find("Standard");

        public VrmGameMaterials(VRM.glTF_VRM_extensions vrm)
        {
            _vrm = vrm;
        }

        public MaterialDescriptor Get(GltfData data, int index)
        {
            if (!_shader) throw new InvalidOperationException("No supported fallback shader is available.");
            var src = data.GLTF.materials[index];
            var vrmMaterial = _vrm?.materialProperties != null && index < _vrm.materialProperties.Count
                ? _vrm.materialProperties[index] : null;
            var textures = new Dictionary<string, TextureDescriptor>();
            var colors = new Dictionary<string, Color>();
            var color = GltfMaterialImportUtils.ImportLinearBaseColorFactor(data, src) ?? Color.white;
            colors["_BaseColor"] = color.gamma;
            colors["_Color"] = color.gamma;

            // VRM 0 materialProperties are the authoritative source for MToon maps.
            // Fall back to glTF PBR for materials without a VRM MainTex.
            if (vrmMaterial != null && VRM.VRMMToonTextureImporter.TryGetTextureFromMaterialProperty(
                    data, vrmMaterial, "_MainTex", out var vrmKey, out var vrmTexture))
            {
                textures["_BaseMap"] = vrmTexture;
                textures["_MainTex"] = vrmTexture;
            }
            else
            {
                var texture = src.pbrMetallicRoughness?.baseColorTexture;
                if (texture != null)
                {
                    var (offset, scale) = GltfTextureImporter.GetTextureOffsetAndScale(texture);
                    if (GltfTextureImporter.TryCreateSrgb(data, texture.index, offset, scale, out var key, out var desc))
                    {
                        textures["_BaseMap"] = desc;
                        textures["_MainTex"] = desc;
                    }
                }
            }

            // Preserve VRM 0 material texture slots supported by the fallback material.
            if (vrmMaterial?.textureProperties != null)
            foreach (var property in vrmMaterial.textureProperties.Keys)
                if (VRM.VRMMToonTextureImporter.TryGetTextureFromMaterialProperty(
                        data, vrmMaterial, property, out var textureKey, out var textureDescriptor))
                    textures[property] = textureDescriptor;

            // Preserve VRM's MToon tint colors when they are present.
            if (vrmMaterial?.vectorProperties != null)
            foreach (var colorName in new[] { "_Color", "_ShadeColor", "_RimColor", "_EmissionColor", "_OutlineColor" })
                if (vrmMaterial.vectorProperties.TryGetValue(colorName, out var rgba) && rgba != null && rgba.Length >= 4)
                    colors[colorName] = new Color(rgba[0], rgba[1], rgba[2], rgba[3]);

            return new MaterialDescriptor(src.name ?? "VRM material", _shader, null, textures,
                new Dictionary<string, float>(), colors, new Dictionary<string, Vector4>(),
                new Action<Material>[] { m => {
                    var floats = vrmMaterial?.floatProperties;
                    var blendMode = floats != null && floats.TryGetValue("_BlendMode", out var mode)
                        ? (int)mode : (src.alphaMode == "BLEND" ? 2 : src.alphaMode == "MASK" ? 1 : 0);
                    bool blend = blendMode == 2 || blendMode == 3;
                    bool mask = blendMode == 1 || src.alphaMode == "MASK";
                    var cull = floats != null && floats.TryGetValue("_CullMode", out var cullValue)
                        ? cullValue : src.doubleSided ? 0f : 2f;
                    // This VRM's Transparent submesh forms the sleeve overlays. Render its
                    // back faces as well so the overlay is present when viewed from inside.
                    if (string.Equals(src.name, "Transparent", StringComparison.OrdinalIgnoreCase))
                        cull = 0f;
                    var cutoff = floats != null && floats.TryGetValue("_Cutoff", out var cutoffValue)
                        ? cutoffValue : src.alphaCutoff;
                    var srcBlend = floats != null && floats.TryGetValue("_SrcBlend", out var srcBlendValue)
                        ? srcBlendValue : blend ? (float)BlendMode.SrcAlpha : (float)BlendMode.One;
                    var dstBlend = floats != null && floats.TryGetValue("_DstBlend", out var dstBlendValue)
                        ? dstBlendValue : blend ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero;
                    var zWrite = floats != null && floats.TryGetValue("_ZWrite", out var zWriteValue)
                        ? zWriteValue : blend && blendMode != 3 ? 0f : 1f;
                    var queue = vrmMaterial != null && vrmMaterial.renderQueue >= 0
                        ? vrmMaterial.renderQueue : blend ? (blendMode == 3 ? 2500 : 3000) : mask ? 2450 : 2000;
                    // This model's HairF is a small hair-card overlay. Alpha clipping keeps
                    // its opaque strands while avoiding a colored translucent square in Unlit.
                    var useHairFAlphaCutout = string.Equals(src.name, "HairF", StringComparison.OrdinalIgnoreCase);
                    if (useHairFAlphaCutout)
                    {
                        blend = false;
                        mask = true;
                        zWrite = 1;
                        queue = 2450;
                        srcBlend = (float)BlendMode.One;
                        dstBlend = (float)BlendMode.Zero;
                        cutoff = Mathf.Max(cutoff, 0.5f);
                    }

                    m.SetFloat("_Cull", cull);
                    m.SetFloat("_Surface", blend ? 1 : 0);
                    m.SetFloat("_AlphaClip", mask ? 1 : 0);
                    m.SetFloat("_Cutoff", cutoff);
                    m.SetFloat("_SrcBlend", srcBlend);
                    m.SetFloat("_DstBlend", dstBlend);
                    m.SetFloat("_ZWrite", zWrite);
                    if (mask) m.EnableKeyword("_ALPHATEST_ON");
                    else m.DisableKeyword("_ALPHATEST_ON");
                    if (blend) m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    else m.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    m.renderQueue = queue;
                    m.SetOverrideTag("RenderType", blend ? "Transparent" : mask ? "TransparentCutout" : "Opaque");
                } });
        }
        public MaterialDescriptor GetGltfDefault(string name = null)
        {
            if (!_shader) throw new InvalidOperationException("No supported fallback shader.");
            return new MaterialDescriptor(name ?? "VRM default", _shader, null,
                new Dictionary<string, TextureDescriptor>(), new Dictionary<string, float>(),
                new Dictionary<string, Color>(), new Dictionary<string, Vector4>(), Array.Empty<Action<Material>>());
        }

    }
}
