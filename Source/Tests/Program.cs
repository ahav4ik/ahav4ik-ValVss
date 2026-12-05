using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using BepInEx;
using BepInEx.Configuration;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using ValVssThermalControl;

internal static class Program
{
    private static int Main(string[] args)
    {
        string root = args[0], plugin = args[1];
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (string directory in new[] { Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixtures"), Path.GetDirectoryName(plugin), Path.Combine(root, "EscapeFromTarkov_Data", "Managed"), Path.Combine(root, "BepInEx", "core"), Path.Combine(root, "BepInEx", "plugins", "spt", "ConfigurationManager") })
            {
                string path = Path.Combine(directory, file);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        try { Run(root); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Run(string root) { IntegrationTests.Run(root); }
}

internal static class IntegrationTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static int _assertions;
    private static Plugin _plugin;
    private static Player.FirearmController _controller;

    internal static void Run(string root)
    {
        Setup();
        var harmony = new Harmony(Plugin.Guid);
        try
        {
            WeaponPatches.Install(harmony);
            var targets = Harmony.GetAllPatchedMethods().Where(m => Harmony.GetPatchInfo(m).Owners.Contains(Plugin.Guid)).ToArray();
            Check(targets.Length == 4, "Only four required game methods patched");
            Check(!targets.Any(m => m.Name == "GetShotOverheat" || m.Name == "get_CoolFactorGun" || m.Name == "GetDurabilityLossOnShot"), "No heat-rate, cooling-rate, or wear patches remain");
            TestDefaultsAndIsolation();
            TestNoHeat();
            TestMalfunctions();
            TestWear();
            TestLocalization(root);
            TestBetterMenu(root);
            TestPersistence();
            Console.WriteLine("PASS: " + _assertions + " assertions against release DLL, SPT 4.1.6, ConfigurationManager and BetterBepInEx's actual settings model.");
            Console.WriteLine("Not covered: actual Unity rendering and live firing.");
        }
        catch (Exception ex) { Console.Error.WriteLine("Test failure: " + ex); throw; }
        finally { try { harmony.UnpatchSelf(); } catch (Exception ex) { Console.Error.WriteLine("Cleanup: " + ex.Message); } Plugin.Instance = null; }
    }

    private static void Setup()
    {
        _plugin = (Plugin)FormatterServices.GetUninitializedObject(typeof(Plugin));
        var config = new ConfigFile(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings-" + System.Guid.NewGuid().ToString("N") + ".cfg"), false);
        config.SaveOnConfigSet = false;
        Set(_plugin, "<Config>k__BackingField", config);
        _plugin.Configure();
        Set(_plugin, "_ready", true);
        Plugin.Instance = _plugin;
        var player = (Player)FormatterServices.GetUninitializedObject(typeof(Player));
        Set(player, "<IsYourPlayer>k__BackingField", true);
        _controller = (Player.FirearmController)FormatterServices.GetUninitializedObject(typeof(Player.FirearmController));
        Set(player, "_handsController", _controller);
        var world = (GameWorld)FormatterServices.GetUninitializedObject(typeof(GameWorld).Assembly.GetType("ClientLocalGameWorld", true));
        world.MainPlayer = player;
        typeof(Singleton<GameWorld>).GetFields(Fields).Single(f => f.IsStatic && f.FieldType == typeof(GameWorld)).SetValue(null, world);
    }

    private static Weapon Gun(string id)
    {
        var template = (WeaponTemplate)FormatterServices.GetUninitializedObject(typeof(WeaponTemplate));
        template._id = id;
        template.AllowOverheat = true;
        template.HeatFactorByShot = 2.17f;
        template.HeatFactorGun = 1.2f;
        template.CoolFactorGun = 2.592f;
        template.Durability = template.MaxDurability = 100;
        template.OperatingResource = 5000;
        template.DurabilityBurnRatio = 1;
        var weapon = (Weapon)FormatterServices.GetUninitializedObject(typeof(Weapon));
        Set(weapon, "<Template>k__BackingField", template);
        Set(weapon, "<MalfState>k__BackingField", new Weapon.MalfunctionState());
        Set(weapon, "_mods", new Mod[0]);
        Set(weapon, "Repairable", FormatterServices.GetUninitializedObject(typeof(RepairableComponent)));
        Set(weapon.Repairable, "_template", template);
        weapon.Repairable.Durability = weapon.Repairable.MaxDurability = 100;
        return weapon;
    }
    private static void Equip(Weapon weapon) { Set(_controller, "_item", weapon); }

    private static void TestDefaultsAndIsolation()
    {
        Check(_plugin.Config.Count == 5, "Only language and four checkboxes registered");
        Check(_plugin.Config.Keys.All(k => _plugin.Config[k].SettingType == typeof(string) || _plugin.Config[k].SettingType == typeof(bool)), "No numeric presets or chance settings");
        Check(_plugin.Language.Value == "English", "English default");
        foreach (var options in new[] { _plugin.Val, _plugin.Vss }) Check(!options.DisableHeat.Value && !options.DisableMalfunctions.Value, "Both checkboxes default off");
        foreach (string id in new[] { ThermalPolicy.ValId, ThermalPolicy.VssId })
        {
            var gun = Gun(id); Equip(gun);
            Check(gun.AllowOverheat, "Vanilla enabled heat preserved");
            float mods;
            Near(gun.GetShotOverheat(1.4f, 1.1f, out mods), 2.17f * 1.2f * 1.4f * 1.1f, "Original heat-per-shot calculation");
            Near(gun.CoolFactorGun, 2.592f, "Original cooling rate");
            gun.Template.AllowOverheat = false;
            Check(!gun.AllowOverheat, "Both-off preserves existing external baseline");
            _plugin.Options(gun).DisableMalfunctions.Value = true;
            gun.MalfState.LastShotOverheat = 180;
            Check(gun.AllowOverheat, "No-malfunctions-only restores heat if server disabled it");
            Near(gun.MalfState.LastShotOverheat, 180, "No-malfunctions-only preserves accumulated heat");
            _plugin.Options(gun).Reset();
        }
        _plugin.Val.DisableHeat.Value = true;
        var vss = Gun(ThermalPolicy.VssId); Equip(vss);
        Check(vss.AllowOverheat, "VSS independent of VAL toggle");
        var botVal = Gun(ThermalPolicy.ValId);
        Check(botVal.AllowOverheat, "Other actors' VAL unaffected");
        var other = Gun("000000000000000000000001"); Equip(other);
        Check(other.AllowOverheat && _plugin.Options(other) == null, "Other equipped weapons excluded");
        _plugin.Val.Reset();
    }

    private static void TestNoHeat()
    {
        foreach (string id in new[] { ThermalPolicy.ValId, ThermalPolicy.VssId })
        {
            var gun = Gun(id); Equip(gun);
            var options = _plugin.Options(gun);
            options.DisableHeat.Value = true;
            Check(!gun.AllowOverheat, "Master toggle blocks heat");
            Check(options.MalfunctionUi.ReadOnly == true, "Second checkbox disabled by master");
            gun.MalfState.LastShotOverheat = 250;
            gun.MalfState.SlideOnOverheatReached = true;
            gun.MalfState.AutoshotTime = 100;
            float mods;
            Near(gun.GetCurrentOverheat(25, null, out mods), 0, "Gameplay temperature zero");
            Near(mods, 1, "Gameplay out-factor initialized");
            Check(!gun.MalfState.SlideOnOverheatReached && gun.MalfState.AutoshotTime == -1, "Thermal hazard flags cleared");
            gun.MalfState.LastShotOverheat = 250;
            Near(gun.GetCurrentOverheat(25, null, new List<Mod>(), out mods), 0, "Visual temperature zero");
            Near(mods, 1, "Visual out-factor initialized");
            options.DisableMalfunctions.Value = true;
            Check(!gun.AllowOverheat, "No-heat takes priority if both stored true");
            options.DisableHeat.Value = false;
            Check(gun.AllowOverheat && options.DisableMalfunctions.Value, "Secondary retained after master off");
            Check(options.MalfunctionUi.ReadOnly == false, "Second checkbox re-enabled");
            options.Reset();
        }
    }

    private static void TestMalfunctions()
    {
        var method = typeof(Player.FirearmController).GetMethod("GetMalfunctionState", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        var before = typeof(WeaponPatches).GetMethod("MalfunctionBefore", BindingFlags.Static | BindingFlags.NonPublic);
        var after = typeof(WeaponPatches).GetMethod("MalfunctionAfter", BindingFlags.Static | BindingFlags.NonPublic);
        foreach (string id in new[] { ThermalPolicy.ValId, ThermalPolicy.VssId })
        {
            var gun = Gun(id); Equip(gun); var options = _plugin.Options(gun);
            foreach (bool heatOff in new[] { true, false })
            {
                options.Reset(); options.DisableHeat.Value = heatOff; options.DisableMalfunctions.Value = !heatOff;
                gun.MalfState.SlideOnOverheatReached = true;
                object[] args = { null, true, true, true, 250f, 100f, Weapon.EMalfunctionSource.Overheat };
                Check((Weapon.EMalfunctionState)method.Invoke(_controller, args) == Weapon.EMalfunctionState.None, "Real method bypasses forced overheat malfunction");
                foreach (Weapon.EMalfunctionState candidate in Enum.GetValues(typeof(Weapon.EMalfunctionState)))
                foreach (Weapon.EMalfunctionSource source in Enum.GetValues(typeof(Weapon.EMalfunctionSource)))
                {
                    object[] selected = { _controller, candidate, source };
                    after.Invoke(null, selected);
                    Check((Weapon.EMalfunctionState)selected[1] == Weapon.EMalfunctionState.None, "Suppresses " + candidate + " from " + source);
                }
            }
            options.Reset();
            object[] vanilla = { _controller, Weapon.EMalfunctionState.None, Weapon.EMalfunctionSource.Overheat };
            Check((bool)before.Invoke(null, vanilla), "Both-off executes original malfunction selection");
            foreach (Weapon.EMalfunctionState candidate in Enum.GetValues(typeof(Weapon.EMalfunctionState)))
            {
                object[] selected = { _controller, candidate, Weapon.EMalfunctionSource.Overheat };
                after.Invoke(null, selected);
                Check((Weapon.EMalfunctionState)selected[1] == candidate, "Both-off preserves " + candidate);
            }
        }
    }

    private static void TestWear()
    {
        var gun = Gun(ThermalPolicy.ValId); Equip(gun); float mods;
        float original = gun.GetDurabilityLossOnShot(1.5f, 1, 0, out mods);
        Check(original > 0, "Normal firing wear nonzero");
        _plugin.Val.DisableHeat.Value = true;
        Near(gun.GetDurabilityLossOnShot(1.5f, 1, 0, out mods), original, "No-heat preserves normal wear calculation");
        _plugin.Val.Reset(); _plugin.Val.DisableMalfunctions.Value = true;
        Near(gun.GetDurabilityLossOnShot(1.5f, 1, 0, out mods), original, "No-malfunctions preserves normal wear calculation");
        _plugin.Val.Reset();
    }

    private static void TestLocalization(string root)
    {
        var manager = Assembly.LoadFrom(Path.Combine(root, "BepInEx", "plugins", "spt", "ConfigurationManager", "ConfigurationManager.dll"));
        var rowType = manager.GetType("ConfigurationManager.ConfigSettingEntry", true);
        var constructor = rowType.GetConstructor(Fields, null, new[] { typeof(ConfigEntryBase), typeof(BaseUnityPlugin) }, null);
        Check(constructor != null, "Installed native settings parser available");
        foreach (string language in new[] { "English", "Русский", "English" })
        {
            _plugin.Language.Value = language;
            bool ru = language == "Русский";
            foreach (var definition in _plugin.Config.Keys)
            {
                object row = constructor.Invoke(new object[] { _plugin.Config[definition], null });
                string label = (string)rowType.GetProperty("DispName").GetValue(row, null);
                string description = (string)rowType.GetProperty("Description").GetValue(row, null);
                string category = (string)rowType.GetProperty("Category").GetValue(row, null);
                var metadata = (BepInPlugin)rowType.GetProperty("PluginInfo").GetValue(row, null);
                Check(metadata.Name == (ru ? "Вал и ВСС" : "VAL & VSS"), "Native plugin header translated");
                Check(!String.IsNullOrEmpty(label) && !String.IsNullOrEmpty(description), "Native name and tooltip populated");
                Check(HasRussian(label) == ru && HasRussian(description) == ru, "Every name and tooltip matches selected language");
                Check(String.IsNullOrEmpty(category) || HasRussian(category) == ru, "Weapon section translated");
                Check((bool)rowType.GetProperty("HideDefaultButton").GetValue(row, null), "No untranslated default button");
            }
        }
        Check(_plugin.Val.HeatUi.DispName == "Disable heat and malfunctions", "Switching back restores English");
    }

    private static void TestPersistence()
    {
        _plugin.Val.Reset(); _plugin.Vss.Reset();
        _plugin.Language.Value = "Русский";
        _plugin.Vss.DisableMalfunctions.Value = true;
        _plugin.Config.Save();
        var reload = new ConfigFile(_plugin.Config.ConfigFilePath, false);
        Check(reload.Bind("Interface", "Language", "English").Value == "Русский", "Language persists");
        Check(reload.Bind("VSS Vintorez", "DisableMalfunctionsKeepHeat", false).Value, "VSS selection persists");
        Check(!reload.Bind("AS VAL", "DisableMalfunctionsKeepHeat", false).Value, "VAL remains independent");
    }

    private sealed class RefreshProbe
    {
        internal int BetterCalls;
        internal int StockCalls;
        internal Action Rebuild;
        private void RebuildModel() { BetterCalls++; if (Rebuild != null) Rebuild(); }
        public void BuildSettingList() { StockCalls++; }
    }

    private static void TestBetterMenu(string root)
    {
        var manager = Assembly.LoadFrom(Path.Combine(root, "BepInEx", "plugins", "spt", "ConfigurationManager", "ConfigurationManager.dll"));
        var rowType = manager.GetType("ConfigurationManager.ConfigSettingEntry", true);
        var baseType = manager.GetType("ConfigurationManager.SettingEntryBase", true);
        var constructor = rowType.GetConstructor(Fields, null, new[] { typeof(ConfigEntryBase), typeof(BaseUnityPlugin) }, null);
        var better = Assembly.Load(File.ReadAllBytes(Path.Combine(root, "BepInEx", "plugins", "BetterBepInEx.dll")));
        var stockType = better.GetType("BetterBepInEx.StockManager", true);
        var modelType = better.GetType("BetterBepInEx.SettingsModel", true);
        var betterPluginType = better.GetType("BetterBepInEx.BetterBepInExPlugin", true);
        Check(betterPluginType.GetMethod("RebuildModel", BindingFlags.Instance | BindingFlags.NonPublic) != null, "Actual BetterBepInEx rebuild entry point exists");
        var stock = Activator.CreateInstance(stockType);
        Set(stock, "_entryProperty", rowType.GetProperty("Entry"));
        var model = Activator.CreateInstance(modelType, new[] { stock });
        var build = modelType.GetMethod("Build");
        var probe = new RefreshProbe();
        probe.Rebuild = delegate {
            var rows = Array.CreateInstance(baseType, _plugin.Config.Count);
            int i = 0;
            foreach (var definition in _plugin.Config.Keys)
                rows.SetValue(constructor.Invoke(new object[] { _plugin.Config[definition], null }), i++);
            build.Invoke(model, new object[] { rows, Array.CreateInstance(baseType, 0), new BaseUnityPlugin[0] });
        };
        foreach (string language in new[] { "English", "Русский", "English" })
        {
            _plugin.Language.Value = language;
            Check(Plugin.RefreshMenu(probe, true), "BetterBepInEx refresh explicitly dispatched");
            bool ru = language == "Русский";
            var rows = (System.Collections.IList)modelType.GetField("AllRows").GetValue(model);
            Check(rows.Count == 5, "BetterBepInEx caches exactly five rows");
            foreach (object row in rows)
            {
                Type t = row.GetType();
                var name = t.GetField("NamePlain").GetValue(row);
                string text = (string)name.GetType().GetProperty("text").GetValue(name, null);
                string description = (string)t.GetField("Description").GetValue(row);
                string section = (string)t.GetField("Section").GetValue(row);
                var page = t.GetField("Page").GetValue(row);
                string title = (string)page.GetType().GetField("DisplayName").GetValue(page);
                Check(HasRussian(text) == ru && HasRussian(description) == ru, "Real cached row title and description translated");
                Check(String.IsNullOrEmpty(section) || HasRussian(section) == ru, "Real cached weapon section translated");
                Check(HasRussian(title) == ru, "Real cached page title translated");
                var entry = (ConfigEntryBase)t.GetField("Entry").GetValue(row);
                if (entry.SettingType == typeof(bool))
                    Check(t.GetField("Kind").GetValue(row).ToString() == "Bool", "Uses native BetterBepInEx toggle, not a blank custom drawer");
            }
        }
        Check(probe.BetterCalls == 3 && probe.StockCalls == 0, "Language changes bypass signature-only stock rebuild interception");
        Check(Plugin.RefreshMenu(probe, false) && probe.StockCalls == 1, "Stock manager fallback remains supported");
    }

    private static bool HasRussian(string text) { return text.Any(c => c >= '\u0400' && c <= '\u04FF'); }
    private static void Set(object target, string name, object value)
    {
        for (Type t = target.GetType(); t != null; t = t.BaseType)
        {
            var field = t.GetField(name, Fields | BindingFlags.DeclaredOnly);
            if (field != null) { field.SetValue(target, value); return; }
        }
        throw new MissingFieldException(name);
    }
    private static void Check(bool ok, string message) { if (!ok) throw new Exception("FAIL: " + message); _assertions++; }
    private static void Near(float value, float expected, string message) { Check(Math.Abs(value - expected) < .0001f, message); }
}
