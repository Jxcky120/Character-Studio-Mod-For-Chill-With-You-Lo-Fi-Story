using BepInEx;
using BepInEx.Logging;
using BepInEx.Configuration;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace CharacterStudio
{
    [BepInPlugin("local.chillwithyou.characterstudio", "Character Studio", "1.0.2")]
    public sealed partial class CharacterStudioPlugin : BaseUnityPlugin
    {
        private ManualLogSource _log;
        private ConfigEntry<KeyCode> _toggleUiKey, _toggleModelKey, _diagnosticsKey;

        private void Awake()
        {
            _log = Logger;
            _toggleUiKey = Config.Bind("Keybinds", "ToggleStudio", KeyCode.F8, "Open or close Character Studio.");
            _diagnosticsKey = Config.Bind("Keybinds", "Diagnostics", KeyCode.F9, "Write a diagnostics report when debugging is enabled.");
            _toggleModelKey = Config.Bind("Keybinds", "ToggleModel", KeyCode.F10, "Load or restore the selected avatar.");
            InitDiagnostics();
            InitStartupModel();
            _log.LogInfo("Character Studio loaded. F8 opens the studio. F10 toggles the model.");
        }

        private void OnEnable() => RefreshDiagnostics(null, System.EventArgs.Empty);
        private void Update()
        {
            UpdateConfigUi();
            UpdateStartupModel();
            UpdateDiagnostics();
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            RestoreModel();
        }

        private void OnDestroy()
        {
            if (_debugEnabled != null) _debugEnabled.SettingChanged -= RefreshDiagnostics;
            ReleaseStyles();
        }
    }
}
