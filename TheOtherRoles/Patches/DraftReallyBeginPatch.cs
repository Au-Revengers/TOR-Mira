using AmongUs.Data;
using AmongUs.GameOptions;
using HarmonyLib;
using TheOtherRoles.CustomGameModes;
using TheOtherRoles.Draft;

namespace TheOtherRoles.Patches;

[HarmonyPatch(typeof(GameStartManager), nameof(GameStartManager.ReallyBegin))]
internal class DraftReallyBeginPatch
{
    [HarmonyPrefix]
    public static bool Prefix(GameStartManager __instance, bool neverShow)
    {
        if (!AmongUsClient.Instance.AmHost) return true;
        if (DraftManager.IsDraftActive) return false;
        if (DraftManager.HasResults) return true;

        DraftManager.Reset();
        if (!shouldDraft()) return true;

        // The original ReallyBegin, taken over - KickNotJoinedPlayers has to run before the
        // slots are built, so the draft call waits at the end. countDownTimer is private and
        // pointless here: the countdown branch is about to be disabled.
        __instance.startState = GameStartManager.StartingStates.Countdown;
        __instance.GameSizePopup.SetActive(false);
        if (neverShow)
        {
            DataManager.Player.Onboarding.AlwaysShowMinPlayerWarning = false;
        }
        DataManager.Player.Onboarding.ViewedMinPlayerWarning = true;
        DataManager.Player.Save();
        __instance.StartButton.gameObject.SetActive(false);
        __instance.StartButtonClient.gameObject.SetActive(false);
        __instance.GameStartTextParent.SetActive(false);
        __instance.startState = GameStartManager.StartingStates.Countdown;
        AmongUsClient.Instance.KickNotJoinedPlayers();

        if (DraftEngine.TryStartDraft(out var reason))
        {
            __instance.startState = GameStartManager.StartingStates.Starting;
            return false;
        }

        TheOtherRolesPlugin.Logger.LogInfo($"[Draft] enabled but not started: {reason}");
        return true; // let vanilla run again: it is the one that may set countDownTimer
    }

    private static bool shouldDraft()
    {
        var options = OptionGroupSingleton<DraftOptions>.Instance;
        if (options == null || !options.EnableDraft.Value) return false;
        if (HideNSeek.isHideNSeekGM || PropHunt.isPropHuntGM) return false;
        return GameOptionsManager.Instance.currentGameOptions.GameMode != GameModes.HideNSeek;
    }
}
