using System;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;

namespace ValVssThermalControl
{
    internal static class WeaponPatches
    {
        internal static void Install(Harmony harmony)
        {
            Patch(harmony, AccessTools.PropertyGetter(typeof(Weapon), "AllowOverheat"), null, nameof(AllowHeat));
            var overheatMethods = typeof(Weapon).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => m.Name == "GetCurrentOverheat").ToArray();
            if (overheatMethods.Length != 2) throw new MissingMethodException("SPT 4.1.6: Weapon.GetCurrentOverheat");
            foreach (var method in overheatMethods)
            {
                int count = method.GetParameters().Length;
                if (count != 3 && count != 4) throw new MissingMethodException(method.ToString());
                Patch(harmony, method, count == 4 ? nameof(CurrentHeatWithMods) : nameof(CurrentHeat), null);
            }
            Patch(harmony, AccessTools.Method(typeof(Player.FirearmController), "GetMalfunctionState", new[] {
                typeof(Ammo), typeof(bool), typeof(bool), typeof(bool), typeof(float), typeof(float), typeof(Weapon.EMalfunctionSource).MakeByRefType() }),
                nameof(MalfunctionBefore), nameof(MalfunctionAfter));
        }

        private static void Patch(Harmony harmony, MethodInfo original, string prefix, string postfix)
        {
            if (original == null) throw new MissingMethodException("SPT 4.1.6: patch target missing");
            harmony.Patch(original, prefix == null ? null : new HarmonyMethod(typeof(WeaponPatches), prefix) { priority = Priority.Last },
                postfix == null ? null : new HarmonyMethod(typeof(WeaponPatches), postfix) { priority = Priority.Last });
        }

        internal static bool IsLocalWeapon(Weapon weapon)
        {
            var world = Singleton<GameWorld>.Instance;
            if (ReferenceEquals(world, null)) return false;
            var player = world.MainPlayer;
            if (ReferenceEquals(player, null) || !player.IsYourPlayer) return false;
            var controller = player.HandsController as Player.FirearmController;
            return !ReferenceEquals(controller, null) && ReferenceEquals(controller.Item, weapon);
        }

        private static WeaponOptions Options(Weapon weapon)
        {
            var plugin = Plugin.Instance;
            return ReferenceEquals(plugin, null) ? null : plugin.Options(weapon);
        }

        private static void AllowHeat(Weapon __instance, ref bool __result)
        {
            var options = Options(__instance);
            if (options == null) return;
            if (options.DisableHeat.Value) __result = false;
            else if (options.DisableMalfunctions.Value) __result = true;
        }

        private static bool ZeroHeat(Weapon weapon, ref float result, ref float modsCoolFactor)
        {
            var options = Options(weapon);
            if (options == null || !options.DisableHeat.Value) return true;
            var state = weapon.MalfState;
            state.LastShotOverheat = 0f;
            state.OverheatBarrelMoveMult = 0f;
            state.OverheatBarrelMoveDir = default(UnityEngine.Vector2);
            state.OverheatFirerateMult = 0f;
            state.OverheatFirerateMultInited = false;
            state.SlideOnOverheatReached = false;
            state.AutoshotChanceInited = false;
            state.AutoshotTime = -1f;
            modsCoolFactor = 1f;
            result = 0f;
            return false;
        }

        private static bool CurrentHeat(Weapon __instance, ref float __result, ref float __2)
        {
            return ZeroHeat(__instance, ref __result, ref __2);
        }
        private static bool CurrentHeatWithMods(Weapon __instance, ref float __result, ref float __3)
        {
            return ZeroHeat(__instance, ref __result, ref __3);
        }

        private static bool MalfunctionBefore(Player.FirearmController __instance,
            ref Weapon.EMalfunctionState __result, ref Weapon.EMalfunctionSource __6)
        {
            var options = Options(__instance.Item);
            if (options == null || !options.BlockAll) return true;
            __result = Weapon.EMalfunctionState.None;
            __6 = default(Weapon.EMalfunctionSource);
            return false;
        }

        private static void MalfunctionAfter(Player.FirearmController __instance,
            ref Weapon.EMalfunctionState __result, ref Weapon.EMalfunctionSource __6)
        {
            var options = Options(__instance.Item);
            if (options == null || !options.BlockAll) return;
            __result = Weapon.EMalfunctionState.None;
            __6 = default(Weapon.EMalfunctionSource);
        }
    }
}
