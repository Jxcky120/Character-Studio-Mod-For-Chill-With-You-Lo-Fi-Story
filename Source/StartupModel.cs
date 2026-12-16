using System;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CharacterStudio
{
    public sealed partial class CharacterStudioPlugin
    {
        private ConfigEntry<bool> _autoLoad;
        private ConfigEntry<string> _lastModel;
        private string _startupPath;
        private Animator _startupCharacter;
        private float _nextStartupCheck;

        private void InitStartupModel()
        {
            _autoLoad = Config.Bind("Startup", "AutoLoad", true, "Load the last successful avatar when the room is ready.");
            _lastModel = Config.Bind("Startup", "LastModel", "", "VRM filename inside CustomCharacters. Updated after a successful load.");
            if (!_autoLoad.Value) return;
            try
            {
                string folder = Path.Combine(Paths.PluginPath, "CustomCharacters");
                if (!Directory.Exists(folder)) return;
                var files = Directory.GetFiles(folder, "*.vrm");
                if (string.IsNullOrEmpty(_lastModel.Value))
                {
                    // Older releases stored per-model profiles but no selection history.
                    if (files.Length == 1 && File.Exists(ConfigPath(files[0]))) _startupPath = files[0];
                }
                else
                {
                    _startupPath = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f), _lastModel.Value, StringComparison.OrdinalIgnoreCase));
                    if (_startupPath == null) _log.LogWarning("Startup VRM missing: " + _lastModel.Value);
                }
            }
            catch (Exception ex) { _log.LogWarning("Could not check startup avatar: " + ex.Message); }
        }

        private void UpdateStartupModel()
        {
            if (_startupPath == null || !_autoLoad.Value || Time.unscaledTime < _nextStartupCheck) return;
            _nextStartupCheck = Time.unscaledTime + .5f;
            var scene = SceneManager.GetSceneByName("RoomScene");
            var character = scene.isLoaded ? FindRoomCharacter(scene) : null;
            // Let the game initialize the animator and outfit across two checks.
            if (character && character == _startupCharacter && character.isInitialized &&
                character.GetComponentsInChildren<SkinnedMeshRenderer>(true).Any(m => m.sharedMesh && !m.forceRenderingOff && m.bones.Length > 0))
            {
                _startupCharacter = null;
                _log.LogInfo("Room ready. Auto-loading " + Path.GetFileName(_startupPath));
                ToggleModel(_startupPath);
            }
            else _startupCharacter = character;
        }
    }
}
