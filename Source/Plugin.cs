using System;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ValVssThermalControl.Tests")]

namespace ValVssThermalControl
{
    [BepInPlugin(Guid, "ahav4ik-ValVss", Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "local.valvss.thermalcontrol";
        public const string Version = "0.2.2";
        private const string ManagerGuid = "com.bepis.bepinex.configurationmanager";
        private const string BetterManagerGuid = "com.mybutthasarash.betterbepinex";
        private static readonly FieldInfo MetadataName = typeof(BepInPlugin).GetField("<Name>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
        internal static Plugin Instance;
        internal WeaponOptions Val;
        internal WeaponOptions Vss;
        internal ConfigEntry<string> Language;
        private BepInPlugin _uiMetadata;
        private ConfigurationManagerAttributes _languageUi;
        private Harmony _harmony;
        private bool _ready;
        private bool _refreshUi;

        private void Awake()
        {
            Instance = this;
            Configure();
            try
            {
                _harmony = new Harmony(Guid);
                WeaponPatches.Install(_harmony);
                _ready = true;
                Logger.LogInfo(Ru ? "Вал и ВСС: мод загружен. Настройки — F12." : "VAL & VSS loaded. Settings: F12.");
            }
            catch (Exception ex)
            {
                if (_harmony != null) _harmony.UnpatchSelf();
                Logger.LogError((Ru ? "Не удалось включить мод: " : "Could not enable plugin: ") + ex);
            }
        }

        internal void Configure()
        {
            _uiMetadata = new BepInPlugin(Guid, "VAL & VSS", Version);
            _languageUi = new ConfigurationManagerAttributes { Category = "", Order = 100, HideDefaultButton = true, PluginInfo = _uiMetadata };
            Language = Config.Bind("Interface", "Language", "English", new ConfigDescription("Language", new AcceptableValueList<string>("English", "Русский"), _languageUi));
            Val = new WeaponOptions(this, "AS VAL");
            Vss = new WeaponOptions(this, "VSS Vintorez");
            Language.SettingChanged += delegate { Localize(); };
            Val.DisableHeat.SettingChanged += delegate { Localize(); };
            Vss.DisableHeat.SettingChanged += delegate { Localize(); };
            Localize();
        }

        internal bool Ru { get { return Language.Value == "Русский"; } }
        internal string T(string en, string ru) { return Ru ? ru : en; }

        internal ConfigEntry<bool> BindToggle(string section, string key, ConfigurationManagerAttributes ui)
        {
            ui.PluginInfo = _uiMetadata;
            ui.HideDefaultButton = true;
            return Config.Bind(section, key, false, new ConfigDescription(key, null, ui));
        }

        internal void Localize()
        {
            // ConfigurationManager groups rows by this shared metadata object.
            // Keeping its identity preserves the expanded group when language changes.
            MetadataName.SetValue(_uiMetadata, T("VAL & VSS", "Вал и ВСС"));
            _languageUi.DispName = T("Language", "Язык");
            _languageUi.Description = T("Interface language. Changes apply immediately.", "Язык интерфейса. Меняется сразу.");
            Val.Localize(this, T("AS VAL", "АС «Вал»"));
            Vss.Localize(this, T("VSS Vintorez", "ВСС «Винторез»"));
            _refreshUi = true;
        }

        private void LateUpdate()
        {
            if (!_refreshUi) return;
            PluginInfo manager;
            // BetterBepInEx intercepts stock BuildSettingList and only rebuilds if
            // the number of settings changed. Localized metadata does not change
            // that signature, so its own cached model must be rebuilt explicitly.
            if (Chainloader.PluginInfos.TryGetValue(BetterManagerGuid, out manager) && !ReferenceEquals(manager.Instance, null))
            {
                var ready = manager.Instance.GetType().GetField("_ready", BindingFlags.Instance | BindingFlags.NonPublic);
                if (ready != null && !(bool)ready.GetValue(manager.Instance)) return;
                if (RefreshMenu(manager.Instance, true)) { _refreshUi = false; return; }
            }
            if (Chainloader.PluginInfos.TryGetValue(ManagerGuid, out manager) && RefreshMenu(manager.Instance, false)) _refreshUi = false;
        }

        internal static bool RefreshMenu(object manager, bool better)
        {
            if (ReferenceEquals(manager, null)) return false;
            var method = manager.GetType().GetMethod(better ? "RebuildModel" : "BuildSettingList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null) return false;
            method.Invoke(manager, null);
            return true;
        }

        internal WeaponOptions Options(EFT.InventoryLogic.Weapon weapon)
        {
            if (!_ready || weapon == null) return null;
            int index = ThermalPolicy.WeaponIndex(weapon.StringTemplateId);
            if (index < 0 || !WeaponPatches.IsLocalWeapon(weapon)) return null;
            return index == 0 ? Val : Vss;
        }

        private void OnDestroy()
        {
            _ready = false;
            if (_harmony != null) _harmony.UnpatchSelf();
            if (ReferenceEquals(Instance, this)) Instance = null;
        }
    }

    internal sealed class WeaponOptions
    {
        internal readonly ConfigEntry<bool> DisableHeat;
        internal readonly ConfigEntry<bool> DisableMalfunctions;
        internal readonly ConfigurationManagerAttributes HeatUi = new ConfigurationManagerAttributes { Order = 20 };
        internal readonly ConfigurationManagerAttributes MalfunctionUi = new ConfigurationManagerAttributes { Order = 10 };
        internal bool BlockAll { get { return DisableHeat.Value || DisableMalfunctions.Value; } }
        internal WeaponOptions(Plugin plugin, string section)
        {
            DisableHeat = plugin.BindToggle(section, "DisableHeatAndMalfunctions", HeatUi);
            DisableMalfunctions = plugin.BindToggle(section, "DisableMalfunctionsKeepHeat", MalfunctionUi);
        }
        internal void Localize(Plugin plugin, string category)
        {
            HeatUi.Category = MalfunctionUi.Category = category;
            HeatUi.DispName = plugin.T("Disable heat and malfunctions", "Отключить нагрев и задержки");
            HeatUi.Description = plugin.T("No heat or malfunctions. Normal firing wear remains.", "Без нагрева и любых задержек. Износ от стрельбы сохраняется.");
            MalfunctionUi.DispName = plugin.T("Disable malfunctions only", "Отключить только задержки");
            MalfunctionUi.Description = plugin.T("No malfunctions. Barrel heat, glow and normal wear remain.", "Без любых задержек. Нагрев, свечение ствола и износ сохраняются.");
            MalfunctionUi.ReadOnly = DisableHeat.Value;
        }
        internal void Reset()
        {
            DisableHeat.Value = false;
            DisableMalfunctions.Value = false;
        }
    }

    // ConfigurationManager reads these public fields by name.
    internal sealed class ConfigurationManagerAttributes
    {
        public string Category;
        public string DispName;
        public string Description;
        public bool? HideDefaultButton;
        public bool? ReadOnly;
        public int? Order;
        public BepInPlugin PluginInfo;
    }
}
