using HarmonyLib;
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
}
