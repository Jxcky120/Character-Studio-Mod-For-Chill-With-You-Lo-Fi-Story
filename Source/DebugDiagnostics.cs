using System;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CharacterStudio
{
    public sealed partial class CharacterStudioPlugin
    {
        private ConfigEntry<bool> _debugEnabled;
        private string _dumpPath;

        private void InitDiagnostics()
        {
            _dumpPath = Path.Combine(Paths.BepInExRootPath, "CharacterStudio-Debug.txt");
            _debugEnabled = Config.Bind("Debug", "Enabled", false,
                "Enable F9 scene dumps, scene load logging and detailed model diagnostics.");
            _debugEnabled.SettingChanged += RefreshDiagnostics;
        }

        private void RefreshDiagnostics(object sender, EventArgs args)
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (!_debugEnabled.Value || !isActiveAndEnabled) return;
            SceneManager.sceneLoaded += OnSceneLoaded;
            _log.LogInfo("Debug enabled. F9 writes diagnostics to " + _dumpPath);
        }

        private void UpdateDiagnostics()
        {
            if (!_debugEnabled.Value || !Input.GetKeyDown(_diagnosticsKey.Value)) return;
            DumpScene("F9");
            if (_model) LogModelVisibility();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _log.LogInfo("Scene loaded: " + scene.name + " (" + scene.path + "), mode=" + mode);
        }

        private void DumpScene(string reason)
        {
            try
            {
                var text = new StringBuilder();
                text.AppendLine("Character Studio diagnostics | " + DateTime.Now.ToString("O"));
                text.AppendLine("Trigger: " + reason);
                text.AppendLine("Unity: " + Application.unityVersion);
                text.AppendLine("Scenes:");
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    Scene scene = SceneManager.GetSceneAt(i);
                    text.AppendLine("  " + scene.name + " path=" + scene.path + " loaded=" + scene.isLoaded);
                    if (!scene.isLoaded) continue;
                    foreach (GameObject root in scene.GetRootGameObjects())
                        AppendTree(text, root.transform, 1);
                }

                AppendModelDiagnostics(text);

                File.AppendAllText(_dumpPath, text.ToString());
                _log.LogInfo("F9 scene dump written to " + _dumpPath);
            }
            catch (Exception ex)
            {
                _log.LogError("Debug dump failed: " + ex);
            }
        }

        private void AppendModelDiagnostics(StringBuilder text)
        {
            text.AppendLine("Loaded VRM mesh/material diagnostics:");
            if (!_model)
            {
                text.AppendLine("  No custom VRM is currently loaded.");
                return;
            }

            foreach (var renderer in _model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = renderer.sharedMesh;
                if (!mesh) continue;
                var uv = mesh.uv;
                text.AppendLine($"  Renderer={renderer.name} active={renderer.gameObject.activeInHierarchy} enabled={renderer.enabled} vertices={mesh.vertexCount} submeshes={mesh.subMeshCount} bounds={mesh.bounds} uvCount={uv.Length} blendShapes={mesh.blendShapeCount}");
                var materials = renderer.sharedMaterials;
                for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                {
                    var material = submesh < materials.Length ? materials[submesh] : null;
                    var triangles = mesh.GetTriangles(submesh);
                    var unique = new System.Collections.Generic.HashSet<int>(triangles);
                    var hasUv = uv.Length == mesh.vertexCount && unique.Count > 0;
                    var minU = float.PositiveInfinity;
                    var minV = float.PositiveInfinity;
                    var maxU = float.NegativeInfinity;
                    var maxV = float.NegativeInfinity;
                    if (hasUv)
                    foreach (var index in unique)
                    {
                        if (index < 0 || index >= uv.Length) continue;
                        minU = Mathf.Min(minU, uv[index].x);
                        minV = Mathf.Min(minV, uv[index].y);
                        maxU = Mathf.Max(maxU, uv[index].x);
                        maxV = Mathf.Max(maxV, uv[index].y);
                    }

                    text.Append($"    Submesh={submesh} triangles={triangles.Length / 3} vertices={unique.Count} material={material?.name ?? "<none>"}");
                    if (hasUv && !float.IsInfinity(minU))
                        text.Append($" uvBounds=({minU:F4},{minV:F4})..({maxU:F4},{maxV:F4})");
                    if (material)
                    {
                        var texture = material.HasProperty("_MainTex") ? material.GetTexture("_MainTex") : null;
                        if (!texture && material.HasProperty("_BaseMap")) texture = material.GetTexture("_BaseMap");
                        text.Append($" shader={material.shader?.name} queue={material.renderQueue} cull={(material.HasProperty("_Cull") ? material.GetFloat("_Cull").ToString("F0") : "n/a")}");
                        if (texture) text.Append($" texture={texture.name} size={texture.width}x{texture.height} type={texture.GetType().Name}");
                        foreach (var map in new[]
                        {
                            ("_EmissionMap", "emission"), ("_OutlineWidthTexture", "outlineMask"),
                            ("_OutlineColorTexture", "outlineColor"), ("_ShadeTexture", "shade"),
                            ("_BumpMap", "normal"), ("_ReceiveShadowTexture", "receiveShadow"),
                            ("_ShadingGradeTexture", "shadingGrade"), ("_RimTexture", "rim"),
                            ("_UvAnimMaskTexture", "uvAnimMask"), ("_SphereAdd", "sphereAdd")
                        })
                        {
                            var mapTexture = material.GetTexture(map.Item1);
                            if (mapTexture) text.Append($" {map.Item2}={mapTexture.name}({mapTexture.width}x{mapTexture.height})");
                        }
                    }
                    text.AppendLine();
                }

            }
        }

        private static void AppendTree(StringBuilder text, Transform transform, int depth)
        {
            GameObject go = transform.gameObject;
            Component[] components = go.GetComponents<Component>();
            string componentNames = string.Join(", ", components.Select(c => c == null ? "<missing>" : c.GetType().FullName));
            bool relevant = go.name.IndexOf("heroine", StringComparison.OrdinalIgnoreCase) >= 0
                || componentNames.IndexOf("Heroine", StringComparison.OrdinalIgnoreCase) >= 0;

            // Keep the hierarchy focused while preserving the full ancestry of each candidate.
            if (relevant)
            {
                text.Append(' ', depth * 2).Append(go.name)
                    .Append(" active=").Append(go.activeInHierarchy)
                    .Append(" layer=").Append(LayerMask.LayerToName(go.layer))
                    .Append(" pos=").Append(go.transform.position)
                    .Append(" components=[").Append(componentNames).AppendLine("]");

                Animator animator = go.GetComponent<Animator>();
                if (animator != null)
                    AppendAnimator(text, animator, depth + 1);
                if (animator != null && animator.isHuman)
                foreach (SkinnedMeshRenderer renderer in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    text.Append(' ', (depth + 1) * 2).Append("SkinnedMeshRenderer name=").Append(renderer.name)
                        .Append(" enabled=").Append(renderer.enabled).Append(" bones=").Append(renderer.bones.Length)
                        .Append(" rootBone=").Append(renderer.rootBone == null ? "<none>" : renderer.rootBone.name).AppendLine();
                    if (!renderer.sharedMesh) continue;
                    for (int shape = 0; shape < renderer.sharedMesh.blendShapeCount; shape++)
                        text.Append(' ', (depth + 2) * 2).Append("blendShape ")
                            .Append(renderer.sharedMesh.GetBlendShapeName(shape)).Append(" weight=")
                            .Append(renderer.GetBlendShapeWeight(shape).ToString("F1")).AppendLine();
                }
            }

            for (int i = 0; i < transform.childCount; i++)
                AppendTree(text, transform.GetChild(i), depth + 1);
        }

        private static void AppendAnimator(StringBuilder text, Animator animator, int depth)
        {
            text.Append(' ', depth * 2).Append("Animator enabled=").Append(animator.enabled)
                .Append(" avatar=").Append(animator.avatar == null ? "<none>" : animator.avatar.name)
                .Append(" avatarValid=").Append(animator.avatar != null && animator.avatar.isValid)
                .Append(" humanoid=").Append(animator.avatar != null && animator.avatar.isHuman)
                .Append(" controller=").Append(animator.runtimeAnimatorController == null ? "<none>" : animator.runtimeAnimatorController.name)
                .Append(" layers=").Append(animator.layerCount).AppendLine();
            if (animator.runtimeAnimatorController == null) return;
            foreach (AnimatorControllerParameter parameter in animator.parameters)
                text.Append(' ', (depth + 1) * 2).Append("param ").Append(parameter.name)
                    .Append(" type=").Append(parameter.type).Append(" default=").Append(parameter.defaultFloat)
                    .Append('/').Append(parameter.defaultInt).Append('/').Append(parameter.defaultBool).AppendLine();
            for (int layer = 0; layer < animator.layerCount; layer++)
            {
                AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(layer);
                text.Append(' ', (depth + 1) * 2).Append("layer ").Append(layer).Append(" stateHash=")
                    .Append(state.fullPathHash).Append(" normalizedTime=").Append(state.normalizedTime)
                    .Append(" inTransition=").Append(animator.IsInTransition(layer)).AppendLine();
            }
        }
    }
}
