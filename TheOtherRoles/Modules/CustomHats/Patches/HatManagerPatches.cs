using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using UnityEngine;

namespace TheOtherRoles.Modules.CustomHats.Patches;

[HarmonyPatch(typeof(HatManager))]
internal static class HatManagerPatches
{
    private static bool isRunning;
    private static bool isLoaded;
    private static float nextMergeAttempt;
    private const float BaseMergeCooldown = 0.2f;
    private const float MaxMergeCooldown = 2f;
    private static float currentCooldown = BaseMergeCooldown;

    [HarmonyPatch(nameof(HatManager.GetHatById))]
    [HarmonyPrefix]
    private static void GetHatByIdPrefix(HatManager __instance)
    {
        if (isRunning || isLoaded) return;
        if (CustomHatManager.UnregisteredHats.Count == 0)
        {
            isLoaded = true;
            return;
        }

        if (Time.realtimeSinceStartup < nextMergeAttempt) return;

        isRunning = true;
        try
        {
            // Hats that are not on disk yet throw inside CreateHatBehaviour, so the ones that are
            // still downloading stay in the list and get merged on a later attempt.
            var rawHats = __instance.allHats;
            if (rawHats == null)
            {
                nextMergeAttempt = Time.realtimeSinceStartup + MaxMergeCooldown;
                return;
            }

            var allHats = rawHats.ToList();
            var cache = new List<CustomHat>(CustomHatManager.UnregisteredHats);
            var added = false;
            var failedCount = 0;

            foreach (var hat in cache)
            {
                try
                {
                    allHats.Add(CustomHatManager.CreateHatBehaviour(hat));
                    CustomHatManager.UnregisteredHats.Remove(hat);
                    added = true;
                }
                catch
                {
                    // This means the file has not been downloaded yet, do nothing...
                    failedCount++;
                }
            }

            if (CustomHatManager.UnregisteredHats.Count == 0)
            {
                isLoaded = true;
                currentCooldown = BaseMergeCooldown;
            }
            else if (failedCount > 0)
            {
                currentCooldown = Mathf.Min(currentCooldown * 1.5f, MaxMergeCooldown);
            }
            else
            {
                currentCooldown = BaseMergeCooldown;
            }

            nextMergeAttempt = Time.realtimeSinceStartup + currentCooldown;
            cache.Clear();

            // only touch hats if something actually changed
            if (added) __instance.allHats = allHats.ToArray();
        }
        catch
        {
            currentCooldown = MaxMergeCooldown;
            nextMergeAttempt = Time.realtimeSinceStartup + currentCooldown;
        }
        finally
        {
            isRunning = false;
        }
    }
}
