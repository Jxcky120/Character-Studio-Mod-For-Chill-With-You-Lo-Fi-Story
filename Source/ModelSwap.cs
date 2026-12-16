using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CharacterStudio
{
    public sealed partial class CharacterStudioPlugin
    {
        private AssetBundle _bundle;
        private GameObject _model;
        private Animator _source;
        private AnimatorCullingMode _oldCulling;
        private SkinnedMeshRenderer[] _hidden;
        private HumanPoseHandler _reader, _writer;
        private HumanPose _pose;
        private Transform _sourceHips, _targetHips;
        private int _visibilityFrames;
        private AvatarAlignment _alignment;
        private readonly List<Mesh> _runtimeMeshCopies = new List<Mesh>();
        private readonly List<FaceExpressionBinding> _faceExpressionBindings = new List<FaceExpressionBinding>();
        private readonly HashSet<int> _faceExpressionTargets = new HashSet<int>();

        private struct FaceExpressionBinding
        {
            public SkinnedMeshRenderer SourceRenderer;
            public int SourceIndex;
            public SkinnedMeshRenderer TargetRenderer;
            public int TargetIndex;
            public string SourceName;
        }

        private struct ArmSegment
        {
            public Vector3 Start;
            public Vector3 End;
            public int Side;
            public int Section;
        }

        private bool _loading; private int _loadGeneration;
        private static Animator FindRoomCharacter(Scene scene)
        {
            return scene.GetRootGameObjects()
                .Where(go => go.activeInHierarchy && go.name == "Character")
                .Select(go => go.GetComponent<Animator>())
                .FirstOrDefault(a => a && a.isActiveAndEnabled && a.isHuman && a.GetComponents<Component>()
                    .Any(c => c && c.GetType().FullName == "Bulbul.HeroineService"));
        }

        private async void ToggleModel(string startupPath = null)
        {
            _startupPath = null;
            if (_loading) { _log.LogInfo("VRM is still loading."); return; }
            if (_model != null || _bundle != null)
            {
                RestoreModel();
                _log.LogInfo("Original character restored.");
                return;
            }

            int generation = ++_loadGeneration;
            try
            {
                var scene = SceneManager.GetSceneByName("RoomScene");
                if (!scene.isLoaded) throw new InvalidOperationException("Enter RoomScene first.");
                var source = FindRoomCharacter(scene);
                if (!source) throw new InvalidOperationException("No active humanoid Character with HeroineService.");

                string folder = Path.Combine(Paths.PluginPath, "CustomCharacters");
                Directory.CreateDirectory(folder);
                if (startupPath != null)
                {
                    if (!File.Exists(startupPath)) return;
                    _selectedVrmPath = startupPath;
                }
                var files = Directory.GetFiles(folder, "*.vrm").OrderBy(Path.GetFileName).ToArray();
                if (files.Length == 0) throw new InvalidOperationException("Put a VRM file in " + folder);
                if (string.IsNullOrEmpty(_selectedVrmPath) || !File.Exists(_selectedVrmPath))
                    _selectedVrmPath = files[0];
                string modelName = Path.GetFileName(_selectedVrmPath);
                _activeSettings = ReadSettings(_selectedVrmPath);
                _loading = true;
                _log.LogInfo("Loading VRM " + modelName);
                // Parse as VRM0 explicitly, so VRM1 cannot silently load as plain glTF.
                UniGLTF.RuntimeGltfInstance instance;
                using (var data = new UniGLTF.AutoGltfFileParser(_selectedVrmPath).Parse())
                {
                    var vrmData = new VRM.VRMData(data);
                    var materialGenerator = new VrmGameMaterials(vrmData.VrmExtension);
                    using (var loader = new VRM.VRMImporterContext(vrmData,
                        materialGenerator: materialGenerator))
                    {
                        instance = await loader.LoadAsync(new UniGLTF.RuntimeOnlyAwaitCaller());
                    }
                }
                if (generation != _loadGeneration || !this || !isActiveAndEnabled ||
                    !source || !scene.isLoaded)
                {
                    instance.Dispose();
                    if (generation == _loadGeneration) _loading = false;
                    return;
                }
                _model = instance.Root;
                instance.ShowMeshes();
                _loading = false;
                SceneManager.MoveGameObjectToScene(_model, scene);
                _model.SetActive(true);
                var target = _model.GetComponent<Animator>();
                if (!target || !target.avatar || !target.avatar.isValid || !target.avatar.isHuman)
                    throw new InvalidOperationException("Prefab root needs a valid humanoid Animator.");
                target.runtimeAnimatorController = null;
                target.enabled = false;
                BuildFaceExpressionMap(source, target);
                _sourceHips = source.GetBoneTransform(HumanBodyBones.Hips);
                _targetHips = target.GetBoneTransform(HumanBodyBones.Hips);
                if (!_sourceHips || !_targetHips)
                    throw new InvalidOperationException("Both humanoids need a hips bone.");
                var meshes = _model.GetComponentsInChildren<SkinnedMeshRenderer>()
                    .Where(m => m.enabled && !m.forceRenderingOff && m.sharedMesh).ToArray();
                if (meshes.Length == 0) throw new InvalidOperationException("No active skinned mesh on prefab.");
                var humanoidBones = Enum.GetValues(typeof(HumanBodyBones)).Cast<HumanBodyBones>()
                    .Where(b => b != HumanBodyBones.LastBone)
                    .Select(source.GetBoneTransform).Where(t => t).ToArray();
                var original = source.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(m => !m.forceRenderingOff &&
                        (m.bones.Any(b => b && humanoidBones.Contains(b)) ||
                         (m.rootBone && m.rootBone.name.StartsWith("Character_", StringComparison.Ordinal))))
                    .ToArray();
                _log.LogInfo("Hiding heroine rig meshes: " + string.Join(", ", original.Select(m => m.name)));
                if (original.Length == 0) throw new InvalidOperationException("No original skinned meshes found.");
                foreach (var t in _model.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = original.FirstOrDefault(m => m.isVisible)?.gameObject.layer ?? source.gameObject.layer;
                foreach (var mesh in meshes)
                {
                    mesh.updateWhenOffscreen = true;
                    mesh.allowOcclusionWhenDynamic = false;
                }

                _reader = new HumanPoseHandler(source.avatar, source.transform);
                _writer = new HumanPoseHandler(target.avatar, target.transform);
                _oldCulling = source.cullingMode;
                _source = source;
                _alignment = new AvatarAlignment(source, target);
                PrepareStudio(target, source);
                _log.LogInfo($"VRM fit scale={_alignment.Scale:F3} anchor={(_alignment.UseEyes ? "eyes" : "head")} auto={_activeSettings.AutoFit}");
                _leftHand = target.GetBoneTransform(HumanBodyBones.LeftHand);
                _rightHand = target.GetBoneTransform(HumanBodyBones.RightHand);
                _leftHandRest = _leftHand ? _leftHand.localPosition : Vector3.zero;
                _rightHandRest = _rightHand ? _rightHand.localPosition : Vector3.zero;
                _accessories = FindGameAccessories(source.transform);
                foreach (var accessory in _accessories) GetSetting(accessory.Name);
                SaveCurrentSettings();
                _activeSettings = LoadCharacterSettings(_selectedVrmPath);
                SaveSettingsIfMissing();
                _accessories = FindGameAccessories(source.transform);
                ApplyAccessorySettings();
                source.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                CopyPose();
                _hidden = original;
                foreach (var mesh in original) mesh.forceRenderingOff = true;
                _log.LogInfo($"Showing {modelName} ({meshes.Length} meshes). F10 restores the original.");
                _visibilityFrames = 30;
                try { if (_lastModel.Value != modelName) _lastModel.Value = modelName; }
                catch (Exception ex) { _log.LogWarning("Could not save startup avatar: " + ex.Message); }
            }
            catch (Exception ex)
            {
                if (generation != _loadGeneration) return;
                RestoreModel();
                _log.LogError("Character swap failed: " + ex);
            }
        }

        private void LateUpdate()
        {
            ProcessQueuedAnimation();
            if (_reader == null) return;
            if (!_source || !_model || !_source.isActiveAndEnabled)
            {
                RestoreModel();
                return;
            }
            try
            {
                CopyPose();
                ApplyAccessorySettings();
                UpdateStudio();
                CopyFaceExpressions();
                ApplyBrightness();
                if (_visibilityFrames > 0 && --_visibilityFrames == 0 && _debugEnabled.Value) LogModelVisibility();
            }
            catch (Exception ex)
            {
                RestoreModel();
                _log.LogError("Pose transfer stopped: " + ex);
            }
        }

        private void CopyPose()
        {
            _model.transform.SetPositionAndRotation(_source.transform.position, _source.transform.rotation);
            _alignment.BeforePose();
            if (_leftHand) _leftHand.localPosition = _leftHandRest;
            if (_rightHand) _rightHand.localPosition = _rightHandRest;
            _model.transform.localScale = Vector3.one * (_activeSettings.AutoFit
                ? _alignment.Scale * _activeSettings.FitScale : _activeSettings.Scale);
            _reader.GetHumanPose(ref _pose);
            // GetHumanPose reports normalized world coordinates. SetHumanPose expects root-relative coordinates.
            float scale = _source.humanScale;
            if (scale <= 0) throw new InvalidOperationException("Invalid source humanoid scale.");
            _pose.bodyPosition = _source.transform.InverseTransformPoint(_pose.bodyPosition * scale) / scale;
            _pose.bodyRotation = Quaternion.Inverse(_source.transform.rotation) * _pose.bodyRotation;
            _writer.SetHumanPose(ref _pose);
            if (_activeSettings.AutoFit)
            {
                _model.transform.rotation *= Quaternion.Euler(_activeSettings.RotationOffset);
                _alignment.Fit(_model.transform, _activeSettings);
                return;
            }
            ApplyHandOffsets();
            // Keep the seat contact point stable across avatars with different proportions.
            _model.transform.position += _sourceHips.position - _targetHips.position + _activeSettings.PositionOffset;
            _model.transform.rotation *= Quaternion.Euler(_activeSettings.RotationOffset);
        }

        private void BuildFaceExpressionMap(Animator source, Animator target)
        {
            _faceExpressionBindings.Clear();
            _faceExpressionTargets.Clear();

            var targets = new List<(SkinnedMeshRenderer Renderer, int Index, string Name, string Preset, string Family)>();
            foreach (var renderer in target.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (!renderer.sharedMesh) continue;
                for (var i = 0; i < renderer.sharedMesh.blendShapeCount; i++)
                {
                    var name = renderer.sharedMesh.GetBlendShapeName(i);
                    var preset = FacePresetFromName(name);
                    if (preset == null) continue;
                    targets.Add((renderer, i, name, preset, FaceFamilyFromName(name)));
                    _faceExpressionTargets.Add(i);
                    renderer.SetBlendShapeWeight(i, 0);
                }
            }

            foreach (var sourceRenderer in source.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = sourceRenderer.sharedMesh;
                if (!mesh || mesh.blendShapeCount == 0) continue;
                for (var i = 0; i < mesh.blendShapeCount; i++)
                {
                    var sourceName = mesh.GetBlendShapeName(i);
                    var preset = FacePresetFromName(sourceName);
                    if (preset == null) continue;
                    var family = FaceFamilyFromName(sourceName);
                    foreach (var destination in targets.Where(t => FaceFamiliesMatch(family, t.Family) && FacePresetsMatch(preset, t.Preset)))
                    {
                        _faceExpressionBindings.Add(new FaceExpressionBinding
                        {
                            SourceRenderer = sourceRenderer,
                            SourceIndex = i,
                            TargetRenderer = destination.Renderer,
                            TargetIndex = destination.Index,
                            SourceName = sourceName
                        });
                    }
                }
            }

            if (_faceExpressionBindings.Count == 0)
            {
                var sourceNames = source.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                    .Where(r => r.sharedMesh && r.sharedMesh.blendShapeCount > 0)
                    .SelectMany(r => Enumerable.Range(0, r.sharedMesh.blendShapeCount)
                        .Select(i => r.name + ":" + r.sharedMesh.GetBlendShapeName(i)))
                    .ToArray();
                _log.LogWarning("No matching face blendshapes found. Source: " +
                    (sourceNames.Length == 0 ? "<none>" : string.Join(", ", sourceNames)));
                return;
            }

            _log.LogInfo("Face blendshape links: " + string.Join(", ", _faceExpressionBindings.Select(b =>
                b.SourceName + " -> " + b.TargetRenderer.sharedMesh.GetBlendShapeName(b.TargetIndex))));
        }

        private void CopyFaceExpressions()
        {
            if (_faceExpressionBindings.Count == 0) return;
            var values = new Dictionary<(SkinnedMeshRenderer Renderer, int Index), float>();
            foreach (var binding in _faceExpressionBindings)
            {
                if (!binding.SourceRenderer || !binding.TargetRenderer) continue;
                var weight = Mathf.Clamp(binding.SourceRenderer.GetBlendShapeWeight(binding.SourceIndex), 0, 100);
                var key = (binding.TargetRenderer, binding.TargetIndex);
                if (!values.TryGetValue(key, out var current) || weight > current) values[key] = weight;
            }
            foreach (var target in _faceExpressionTargets)
            {
                foreach (var binding in _faceExpressionBindings.Where(b => b.TargetIndex == target))
                {
                    if (!binding.TargetRenderer) continue;
                    values.TryGetValue((binding.TargetRenderer, target), out var weight);
                    binding.TargetRenderer.SetBlendShapeWeight(target, weight);
                }
            }
        }

        private static string FacePresetFromName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var normalized = name.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "")
                .Replace(" ", "").Replace(".", "").Replace("２", "2")
                .Replace("blendshape1", "").Replace("blendshape", "");
            if (normalized.Contains("blinkr") || normalized.Contains("blinkright") || normalized.Contains("closer") ||
                normalized.Contains("winkright") || normalized.Contains("wink2right") ||
                ((normalized.Contains("ウィンク") || normalized.Contains("ｳｨﾝｸ")) && normalized.Contains("右"))) return "blink_r";
            if (normalized.Contains("blinkl") || normalized.Contains("blinkleft") || normalized.Contains("closel") ||
                normalized.Contains("winkleft") || normalized.Contains("wink2") ||
                normalized.Contains("ウィンク") || normalized.Contains("ｳｨﾝｸ")) return "blink_l";
            if (normalized.Contains("blink") || normalized.Contains("eyeclose") ||
                normalized.Contains("closeeye") || normalized.Contains("まばたき") ||
                normalized.Contains("目閉")) return "blink";

            if (normalized.Contains("anger") || normalized.Contains("angry") || normalized.Contains("怒り"))
                return "angry";
            if (normalized.Contains("narrow") && (normalized.Contains("mouth") || normalized.Contains("mth"))) return "i";
            if (normalized.Contains("wide") && (normalized.Contains("mouth") || normalized.Contains("mth"))) return "a";
            if (normalized.Contains("joy") || normalized.Contains("happy") || normalized.Contains("smile") ||
                normalized.Contains("ワ") || normalized.Contains("はぅ")) return "joy";
            if (normalized.Contains("fun") || normalized.Contains("笑い")) return "fun";

            if (normalized == "a" || normalized == "あ" || normalized == "moutha" ||
                normalized == "mouthaa" || normalized == "vowela" ||
                ((normalized.Contains("mouth") || normalized.Contains("mth") || normalized.Contains("vowel")) && normalized.EndsWith("a"))) return "a";
            if (normalized == "i" || normalized == "い" || normalized == "mouthi" ||
                normalized == "mouthii" || normalized == "voweli" ||
                ((normalized.Contains("mouth") || normalized.Contains("mth") || normalized.Contains("vowel")) && normalized.EndsWith("i"))) return "i";
            if (normalized == "u" || normalized == "う" || normalized == "mouthu" ||
                normalized == "mouthuu" || normalized == "vowelu" ||
                ((normalized.Contains("mouth") || normalized.Contains("mth") || normalized.Contains("vowel")) && normalized.EndsWith("u"))) return "u";
            if (normalized == "e" || normalized == "え" || normalized == "mouthe" ||
                normalized == "mouthee" || normalized == "vowele" ||
                ((normalized.Contains("mouth") || normalized.Contains("mth") || normalized.Contains("vowel")) && normalized.EndsWith("e"))) return "e";
            if (normalized == "o" || normalized == "お" || normalized == "moutho" ||
                normalized == "mouthoo" || normalized == "vowelo" ||
                ((normalized.Contains("mouth") || normalized.Contains("mth") || normalized.Contains("vowel")) && normalized.EndsWith("o"))) return "o";
            return null;
        }

        private static string FaceFamilyFromName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "all";
            var normalized = name.Trim().ToLowerInvariant().Replace("_", "").Replace("-", "")
                .Replace(" ", "").Replace(".", "").Replace("blendshape1", "").Replace("blendshape", "");
            if (normalized.Contains("eyebrow") || normalized.Contains("eyeblow") ||
                normalized.Contains("brow") || normalized.Contains("brw")) return "brow";
            if (normalized.Contains("eye") || normalized.Contains("blink") || normalized.Contains("wink")) return "eye";
            if (normalized.Contains("mouth") || normalized.Contains("mth")) return "mouth";
            return "all";
        }

        private static bool FaceFamiliesMatch(string source, string target)
        {
            // Some VRMs use locale-specific names that don't identify a facial region.
            // Keep preset matching as a fallback for those shapes; use strict regions when both are known.
            return source == target || source == "all" || target == "all";
        }

        private static bool FacePresetsMatch(string source, string target)
        {
            // Keep general blinks separate from left/right blinks. Some avatars have all
            // three shapes, and driving them together can fold the eyelids too far inward.
            return source == target;
        }

        private void FixCostumeLiningUvs(Animator avatar)
        {
            var renderer = _model.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .FirstOrDefault(r => r.sharedMesh && r.sharedMaterials.Any(m => m &&
                    string.Equals(m.name.Split(' ')[0], "Costume", StringComparison.OrdinalIgnoreCase)));
            if (!renderer) return;

            var materials = renderer.sharedMaterials;
            var costumeSubmesh = Array.FindIndex(materials, m => m &&
                string.Equals(m.name.Split(' ')[0], "Costume", StringComparison.OrdinalIgnoreCase));
            var sourceMesh = renderer.sharedMesh;
            if (costumeSubmesh < 0 || costumeSubmesh >= sourceMesh.subMeshCount) return;

            var segments = new List<ArmSegment>();
            AddArmSegments(avatar, renderer.transform, HumanBodyBones.LeftUpperArm,
                HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0, segments);
            AddArmSegments(avatar, renderer.transform, HumanBodyBones.RightUpperArm,
                HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 1, segments);
            if (segments.Count == 0) return;

            var mesh = Instantiate(sourceMesh);
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uv = mesh.uv;
            if (normals.Length != vertices.Length || uv.Length != vertices.Length)
            {
                Destroy(mesh);
                return;
            }

            var costumeVertices = new HashSet<int>(mesh.GetTriangles(costumeSubmesh));
            var sharedWithOtherMaterial = new HashSet<int>();
            for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                if (submesh == costumeSubmesh) continue;
                foreach (var vertex in mesh.GetTriangles(submesh))
                    if (costumeVertices.Contains(vertex)) sharedWithOtherMaterial.Add(vertex);
            }

            var armRadius = Mathf.Clamp(mesh.bounds.size.y * 0.04f, 0.04f, 0.075f);
            var liningRange = Mathf.Clamp(mesh.bounds.size.y * 0.015f, 0.012f, 0.03f);
            var candidates = new List<(int Index, int Side, Vector3 Radial, bool Inner)>();
            foreach (var index in costumeVertices)
            {
                if (sharedWithOtherMaterial.Contains(index)) continue;
                var vertex = vertices[index];
                var nearestDistance = float.MaxValue;
                var nearestRadial = Vector3.zero;
                var nearestSide = -1;
                foreach (var segment in segments)
                {
                    var point = ClosestPointOnSegment(vertex, segment.Start, segment.End);
                    var radial = vertex - point;
                    var distance = radial.magnitude;
                    if (distance < nearestDistance)
                    {
                        nearestDistance = distance;
                        nearestRadial = radial;
                        nearestSide = segment.Side;
                    }
                }

                if (nearestSide < 0 || nearestDistance > armRadius || nearestRadial.sqrMagnitude < 0.000001f)
                    continue;
                var normal = normals[index].normalized;
                var facingRadially = Vector3.Dot(normal, nearestRadial.normalized);
                if (facingRadially < -0.25f)
                    candidates.Add((index, nearestSide, nearestRadial.normalized, true));
                else if (facingRadially > 0.25f)
                    candidates.Add((index, nearestSide, nearestRadial.normalized, false));
            }

            var maxDistanceSquared = liningRange * liningRange;
            var changed = 0;
            foreach (var inner in candidates)
            {
                if (!inner.Inner) continue;
                var closestOuter = -1;
                var closestDistance = maxDistanceSquared;
                foreach (var outer in candidates)
                {
                    if (outer.Inner || outer.Side != inner.Side) continue;
                    if (Vector3.Dot(normals[inner.Index].normalized, normals[outer.Index].normalized) > -0.15f)
                        continue;
                    var distance = (vertices[inner.Index] - vertices[outer.Index]).sqrMagnitude;
                    if (distance >= closestDistance) continue;
                    closestDistance = distance;
                    closestOuter = outer.Index;
                }

                if (closestOuter < 0) continue;
                uv[inner.Index] = uv[closestOuter];
                changed++;
            }

            if (changed > 0)
            {
                mesh.uv = uv;
                renderer.sharedMesh = mesh;
                _runtimeMeshCopies.Add(mesh);
                _log.LogInfo($"Matched {changed} lining UVs to the outer sleeve texture; body and hand geometry was left unchanged.");
            }
            else Destroy(mesh);
        }

        private static void AddArmSegments(Animator avatar, Transform meshTransform,
            HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand, int side,
            List<ArmSegment> segments)
        {
            var upperBone = avatar.GetBoneTransform(upper);
            var lowerBone = avatar.GetBoneTransform(lower);
            var handBone = avatar.GetBoneTransform(hand);
            if (!upperBone || !lowerBone || !handBone) return;
            var upperPosition = meshTransform.InverseTransformPoint(upperBone.position);
            var lowerPosition = meshTransform.InverseTransformPoint(lowerBone.position);
            var handPosition = meshTransform.InverseTransformPoint(handBone.position);
            segments.Add(new ArmSegment { Start = upperPosition, End = lowerPosition, Side = side, Section = 0 });
            segments.Add(new ArmSegment { Start = lowerPosition, End = handPosition, Side = side, Section = 1 });
        }

        private static Vector3 ClosestPointOnSegment(Vector3 point, Vector3 start, Vector3 end)
        {
            var segment = end - start;
            var lengthSquared = segment.sqrMagnitude;
            if (lengthSquared < 0.000001f) return start;
            var t = Mathf.Clamp01(Vector3.Dot(point - start, segment) / lengthSquared);
            return start + segment * t;
        }

        private void LogModelVisibility()
        {
            if (!_model) return;
            if (_activeSettings.AutoFit)
                _log.LogInfo($"Auto fit scale={_model.transform.localScale.y:F3} head={_alignment.HeadFactor:F3} follow={_activeSettings.HandFollow:F2} hip displacement={Vector3.Distance(_sourceHips.position, _targetHips.position)*100:F1} cm, {_alignment.HandReport}");
            if (_activeSettings.AutoLift)
                _log.LogInfo($"Auto lift (mm) glasses={_glassesAuto*1000:F1} headset={_headsetAuto*1000:F1}");
            _log.LogInfo($"VRM placement root={_model.transform.position:F3} sourceHips={_sourceHips.position:F3} targetHips={_targetHips.position:F3}");
            foreach (var mesh in _model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                _log.LogInfo($"VRM mesh {mesh.name} active={mesh.gameObject.activeInHierarchy} enabled={mesh.enabled} visible={mesh.isVisible} layer={mesh.gameObject.layer} bounds={mesh.bounds}");
                foreach (var material in mesh.sharedMaterials)
                    if (material) _log.LogInfo($"VRM material {material.name} shader={material.shader?.name} supported={material.shader?.isSupported} passes={material.passCount} queue={material.renderQueue} cull={(material.HasProperty("_Cull") ? material.GetFloat("_Cull").ToString("F0") : "n/a")} surface={(material.HasProperty("_Surface") ? material.GetFloat("_Surface").ToString("F0") : "n/a")} zwrite={(material.HasProperty("_ZWrite") ? material.GetFloat("_ZWrite").ToString("F0") : "n/a")}");
                foreach (var camera in Camera.allCameras)
                    _log.LogInfo($"VRM camera {camera.name} layerIncluded={(camera.cullingMask & (1 << mesh.gameObject.layer)) != 0} viewport={camera.WorldToViewportPoint(mesh.bounds.center):F3}");
            }
        }

        private void RestoreModel()
        {
            StopPreview();
            _portrait=null; _previewTarget=null; _clips=Array.Empty<AnimationClip>();
            ++_loadGeneration; _loading = false;
            if (_hidden != null)
                foreach (var mesh in _hidden)
                    if (mesh) mesh.forceRenderingOff = false;
            _hidden = null;
            if (_source) _source.cullingMode = _oldCulling;
            _source = null;
            _sourceHips = _targetHips = null;
            RestoreAccessories();
            _leftHand = _rightHand = null;
            _alignment = null;
            _accessories = Array.Empty<AccessoryRuntime>();
            RestoreAccessories();
            _accessories = Array.Empty<AccessoryRuntime>();
            _visibilityFrames = 0;
            _reader?.Dispose();
            _writer?.Dispose();
            _faceExpressionBindings.Clear();
            _faceExpressionTargets.Clear();
            _reader = _writer = null;
            _pose = default;
            foreach (var mesh in _runtimeMeshCopies)
                if (mesh) Destroy(mesh);
            _runtimeMeshCopies.Clear();
            if (_model)
            {
                _model.SetActive(false);
                Destroy(_model);
            }
            _tints.Clear();
            _model = null;
            if (_bundle) _bundle.Unload(true);
            _bundle = null;
        }
    }
}
