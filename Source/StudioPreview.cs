using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using VRM;

namespace CharacterStudio
{
    public sealed partial class CharacterStudioPlugin
    {
        private Texture2D _portrait;
        private Animator _previewTarget;
        private AnimationClip[] _clips = Array.Empty<AnimationClip>();
        private AnimationClip _playing, _requested;
        private PlayableGraph _graph;
        private bool _browse, _events;
        private float _elapsed;
        private string _search = "";

        private void PrepareStudio(Animator target, Animator source)
        {
            _previewTarget = target;
            _portrait = target.GetComponent<VRMMeta>()?.Meta?.Thumbnail;
            _clips = (source.runtimeAnimatorController ? source.runtimeAnimatorController.animationClips : Array.Empty<AnimationClip>())
                .Where(c => c && c.isHumanMotion && !c.legacy).Distinct()
                .OrderBy(c => c.name).ToArray();
            _log.LogInfo($"Studio found {_clips.Length} humanoid clips. Window clips: " +
                string.Join(", ",_clips.Where(c=>c.name.ToLowerInvariant().Contains("window")).Select(c=>c.name)));
        }

        private void UpdateStudio()
        {
            if (!_requested && !_graph.IsValid()) return;
            var root = _model.transform;
            var pos = root.position;
            var rot = root.rotation;
            var hips = _targetHips.position;
            var head = _previewTarget.GetBoneTransform(HumanBodyBones.Head);
            var priorHead = head.position;
            var priorRotation = head.rotation;
            try
            {
                if (_requested)
                {
                    var clip = _requested;
                    StopPreview();
                    _playing = clip;
                    _elapsed = 0;
                    _events = _previewTarget.fireEvents;
                    _previewTarget.fireEvents = false;
                    _previewTarget.enabled = true;
                    _graph = PlayableGraph.Create("Studio preview");
                    _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var output = AnimationPlayableOutput.Create(_graph,"Avatar",_previewTarget);
                    output.SetSourcePlayable(AnimationClipPlayable.Create(_graph,clip));
                    _graph.Play();
                }
                _elapsed += Time.deltaTime;
                if (_elapsed >= _playing.length) StopPreview();
                else _graph.Evaluate(Time.deltaTime);
            }
            catch(Exception e)
            {
                _log.LogWarning("Preview failed: " + e);
                StopPreview();
            }
            finally
            {
                root.SetPositionAndRotation(pos,rot);
                _targetHips.position = hips;
            }
            if (!_playing) return;
            var delta = head.rotation * Quaternion.Inverse(priorRotation);
            var sourceHead = _source.GetBoneTransform(HumanBodyBones.Head);
            foreach (var item in _accessories)
            {
                var t = item.Transform;
                if (!t || !t.gameObject.activeInHierarchy || !t.IsChildOf(sourceHead)) continue;
                item.BeforePreview = t.localRotation;
                item.PreviewMoved = true;
                t.SetPositionAndRotation(head.position + delta * (t.position - priorHead), delta * t.rotation);
            }
        }

        private void RestorePreviewAccessories()
        {
            foreach (var item in _accessories)
            {
                if (!item.PreviewMoved) continue;
                if (item.Transform) item.Transform.localRotation = item.BeforePreview;
                item.PreviewMoved = false;
            }
        }

        private void StopPreview()
        {
            RestorePreviewAccessories();
            _requested = null;
            if (_graph.IsValid()) _graph.Destroy();
            if (_previewTarget && _playing)
            {
                _previewTarget.enabled = false;
                _previewTarget.fireEvents = _events;
            }
            _playing = null;
        }

        private bool DrawClipBrowser()
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Clip preview",_browse ? _visibleButtonStyle : _buttonStyle)) _browse=true;
            if (GUILayout.Button("Room actions",!_browse ? _visibleButtonStyle : _buttonStyle))
            {
                StopPreview();
                _browse=false;
            }
            GUILayout.EndHorizontal();
            if (!_browse) return false;
            GUILayout.Label("Head accessories follow  /  Props stay in place",_muted);
            if (_playing && GUILayout.Button("Stop  /  "+_playing.name,_hiddenButtonStyle)) StopPreview();
            _search=GUILayout.TextField(_search,GUILayout.Height(28),GUILayout.ExpandWidth(true));
            var count=0;
            foreach(var clip in _clips)
            {
                string label=clip.name.Replace('_',' ');
                var key = label.Replace(" ","").ToLowerInvariant();
                if (!key.Contains("window") && key.Contains("wild001motion8") && !key.Contains("motion80"))
                    label = "Open window  /  " + label;
                if (!key.Contains("window") && key.Contains("wild001motion9") && !key.Contains("motion90"))
                    label = "Close window  /  " + label;
                if(label.Replace(" ","").IndexOf(_search.Replace(" ",""),StringComparison.OrdinalIgnoreCase)<0) continue;
                count++;
                if(GUILayout.Button(label,_buttonStyle,GUILayout.Height(32))) _requested=clip;
            }
            if(count==0) GUILayout.Label("No matching humanoid clips in this controller.",_muted);
            return true;
        }
    }
}
