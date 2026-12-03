using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace DeckUtil;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public static void Initialize()
    {
        new Harmony("DeckUtil.DeckSort").PatchAll(typeof(ModEntry).Assembly);
        Log.Info("[DeckUtil] Initialized.");
    }

    [HarmonyPatch(typeof(LocManager), nameof(LocManager.Initialize))]
    private static class EnglishLocalizationPreload
    {
        [HarmonyPostfix]
        private static void Preload()
        {
            var localization = LocManager.Instance;
            if (localization.Language == "eng")
            {
                return;
            }

            // Populate the same cache as the game's English override without firing a locale change.
            var managerType = typeof(LocManager);
            var cache = AccessTools.Field(managerType, "_engTables");
            var load = AccessTools.Method(managerType, "LoadTablesFromPath", [typeof(string), typeof(bool)]);
            if (cache is null || load?.IsStatic != true || cache.GetValue(localization) is not null)
            {
                return;
            }

            try
            {
                if (load.Invoke(null, ["eng", false]) is ITuple { Length: 3 } tables &&
                    tables[1] is false && cache.FieldType.IsInstanceOfType(tables[0]))
                {
                    cache.SetValue(localization, tables[0]);
                    Log.Info("[DeckUtil] Preloaded English localization.");
                }
            }
            catch (Exception exception)
            {
                Log.Warn($"[DeckUtil] Could not preload English localization: {exception.GetBaseException().Message}");
            }
        }
    }
}
