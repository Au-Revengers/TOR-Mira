using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AmongUs.GameOptions;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using HarmonyLib;
using MiraAPI.GameModes;
using TheOtherRoles.CustomGameModes;
using TheOtherRoles.Draft;
using TheOtherRoles.Events;
using TheOtherRoles.Networking;
using UnityEngine;

namespace TheOtherRoles.Patches;

[HarmonyPatch(typeof(RoleManager), nameof(RoleManager.SelectRoles))]
internal class RoleAllocationPatch
{
    [HarmonyPostfix]
    public static void Postfix()
    {
        if (!AmongUsClient.Instance.AmHost) return;
        if (DraftManager.HasResults) return; // the draft bounds its own offers with the same options
        if (HideNSeek.isHideNSeekGM || PropHunt.isPropHuntGM ||
            GameOptionsManager.Instance.currentGameOptions.GameMode == GameModes.HideNSeek)
            return;

        AmongUsClient.Instance.StartCoroutine(EnforceAllocation().WrapToIl2Cpp());
    }

    private static IEnumerator EnforceAllocation()
    {
        // CoSetRole waits for the GameManager before it writes any role, so wait the same way.
        var waited = 0f;
        while (GameManager.Instance == null && waited < 3f)
        {
            waited += Time.deltaTime;
            yield return null;
        }
        yield return new WaitForSeconds(0.1f); // let the roll's queued messages reach everyone first

        var limits = RoleAllocationOptions.Limits();
        var maxes = new[] { limits.crewMax, limits.impMax, limits.neutralMax };
        var mins = new[] { limits.crewMin, limits.impMin, limits.neutralMin };

        for (var guard = 0; guard < 30; guard++)
        {
            var counts = new[]
            {
                specials(DraftPool.CrewSeat), specials(DraftPool.ImpostorSeat), specials(DraftPool.NeutralSeat)
            };

            // A Godfather only arrives as the full family: without two seats to spare for Mafioso
            // and Janitor he would sit in an impostor seat the allocation never opened.
            if (Godfather.godfather != null && counts[DraftPool.ImpostorSeat] + 2 > limits.impMax)
            {
                demote(Godfather.godfather);
                continue;
            }

            var over = -1;
            for (var f = 0; f < 3; f++)
            {
                if (counts[f] <= maxes[f]) continue;
                over = f;
                break;
            }

            if (over >= 0)
            {
                demoteOne(over);
                continue;
            }

            var under = -1;
            for (var f = 0; f < 3; f++)
            {
                if (counts[f] >= mins[f]) continue;
                under = f;
                break;
            }

            if (under < 0 || !promoteOne(under)) yield break;
        }
    }

    // Faction indices match DraftPool: 0 crew, 1 impostor, 2 neutral. Only custom roles count,
    // the plain seats they may become do not.
    internal static int specials(int faction) =>
        alive().Count(p => !isPlain(p) && factionOf(p) == faction);

    private static List<PlayerControl> alive()
    {
        return PlayerControl.AllPlayerControls.ToArray()
            .Where(p => p != null && p.Data != null && !p.Data.Disconnected && !p.Data.IsDead).ToList();
    }

    // The role is read off the game's own RoleTypes: display rules such as the hidden
    // Schrodinger Cat would otherwise report a custom role as a plain crewmate.
    private static bool isPlain(PlayerControl player) =>
        player.Data.RoleType is RoleTypes.Crewmate or RoleTypes.Impostor;

    private static RoleId roleIdOf(PlayerControl player)
    {
        var roleType = player.Data.RoleType;
        if (roleType == RoleTypes.Impostor) return RoleId.Impostor;
        if (roleType == RoleTypes.Crewmate) return RoleId.Crewmate;
        return MiraAPI.Roles.CustomRoleManager.GetCustomRoleBehaviour(roleType, out var behaviour) &&
               behaviour is ITorRole tor ? tor.TorRoleId : RoleId.Crewmate;
    }

    private static int factionOf(PlayerControl player) => DraftPool.FactionOf(roleIdOf(player));

    private static void demoteOne(int faction)
    {
        // The replaceable roles are the vanilla like specials; the win conditions keep their seat
        // as long as the maximum allows it.
        var players = alive().Where(p => !isPlain(p) && factionOf(p) == faction)
            .OrderBy(p => RoleSelectionEvents.ReplaceableRoles.Contains(roleIdOf(p)) ? 0 : 1)
            .ThenBy(_ => Helpers.rnd.Next()).ToList();
        if (players.Count == 0) return;

        demote(players[0]);
    }

    private static void demote(PlayerControl player)
    {
        var plain = factionOf(player) == DraftPool.ImpostorSeat ? RoleId.Impostor : RoleId.Crewmate;
        PlayerControl.LocalPlayer.RpcSetRole((byte)plain, player.PlayerId);
    }

    private static bool promoteOne(int faction)
    {
        // A neutral seat sits on a crew base, so both draw from the plain crewmates.
        var baseFaction = faction == DraftPool.ImpostorSeat ? DraftPool.ImpostorSeat : DraftPool.CrewSeat;
        var pool = alive().Where(p => isPlain(p) && factionOf(p) == baseFaction).ToList();
        if (pool.Count == 0) return false;

        var taken = new HashSet<byte>(alive().Select(x => (byte)roleIdOf(x)));
        var guesserMode = CustomGameModeManager.ActiveMode is TorGuesserMode;
        var candidates = new List<(ITorRole Role, int Chance)>();
        foreach (var role in MiraAPI.Roles.CustomRoleManager.AllRoles.OfType<ITorRole>())
        {
            var id = role.TorRoleId;
            var chance = role.GetChance();
            if (chance is not > 0 || !role.CanSpawnOnCurrentMode()) continue;
            if (role.GetRoleInfo().isModifier || taken.Contains((byte)id)) continue;
            if (NeverPromoted.Contains(id)) continue;
            if (guesserMode && (id == RoleId.NiceGuesser || id == RoleId.EvilGuesser)) continue;
            if (DraftPool.FactionOf(id) != faction) continue;
            if (CustomOptionHolder.blockedRolePairings.TryGetValue((byte)id, out var blocked) &&
                blocked.Any(taken.Contains)) continue;

            candidates.Add((role, chance.Value));
        }

        if (candidates.Count == 0) return false;

        var roll = Helpers.rnd.Next(candidates.Sum(x => x.Chance));
        foreach (var (role, chance) in candidates)
        {
            roll -= chance;
            if (roll >= 0) continue;

            PlayerControl.LocalPlayer.RpcSetRole((byte)role.TorRoleId,
                pool[Helpers.rnd.Next(pool.Count)].PlayerId);
            return true;
        }

        return false;
    }

    // Seats that only exist next to another one or through a conversion, never on their own.
    private static readonly RoleId[] NeverPromoted =
    {
        RoleId.Crewmate, RoleId.Impostor, RoleId.Sidekick, RoleId.Pursuer,
        RoleId.Mafioso, RoleId.Janitor, RoleId.Godfather, RoleId.Prosecutor
    };
}
