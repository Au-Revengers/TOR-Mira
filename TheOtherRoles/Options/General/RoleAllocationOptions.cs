using MiraAPI.GameOptions.OptionTypes;
using MiraAPI.Utilities;

namespace TheOtherRoles.Options;

/// <summary>
/// How many seats each faction may take. These used to sit inside the draft's own group, but they
/// are not a draft setting: the draft bounds its offers with them and the normal Mira API roll is
/// trimmed to the same numbers, so they live in their own group now and are always visible.
/// </summary>
public class RoleAllocationOptions : TorGameOptionGroup
{
    public override uint GroupPriority => 55;
    public override string GroupName => TorOptions.Title("Opt-Heading,18");

    public ModdedNumberOption CrewRolesMin { get; } =
        new("Opt-General,43", 0f, 0f, 15f, 1f, MiraNumberSuffixes.None, "0");

    public ModdedNumberOption CrewRolesMax { get; } =
        new("Opt-General,44", 15f, 0f, 15f, 1f, MiraNumberSuffixes.None, "0");

    public ModdedNumberOption ImpRolesMin { get; } =
        new("Opt-General,45", 1f, 0f, 3f, 1f, MiraNumberSuffixes.None, "0");

    public ModdedNumberOption ImpRolesMax { get; } =
        new("Opt-General,46", 3f, 0f, 3f, 1f, MiraNumberSuffixes.None, "0");

    public ModdedNumberOption NeutralRolesMin { get; } =
        new("Opt-General,47", 0f, 0f, 15f, 1f, MiraNumberSuffixes.None, "0");

    public ModdedNumberOption NeutralRolesMax { get; } =
        new("Opt-General,48", 15f, 0f, 15f, 1f, MiraNumberSuffixes.None, "0");

    // The one clamping the draft and the normal roll both read, so the two can never drift apart.
    public static (int crewMin, int crewMax, int impMin, int impMax, int neutralMin, int neutralMax) Limits()
    {
        var options = OptionGroupSingleton<RoleAllocationOptions>.Instance;
        if (options == null) return (0, 15, 1, 3, 0, 15);

        var crewMax = (int)options.CrewRolesMax.Value;
        var neutralMax = (int)options.NeutralRolesMax.Value;
        var impMax = System.Math.Min((int)options.ImpRolesMax.Value, TorSpawn.ImpostorSeats);
        var crewMin = System.Math.Min((int)options.CrewRolesMin.Value, crewMax);
        var neutralMin = System.Math.Min((int)options.NeutralRolesMin.Value, neutralMax);
        var impMin = System.Math.Min(System.Math.Min((int)options.ImpRolesMin.Value, impMax), TorSpawn.ImpostorSeats);
        return (crewMin, crewMax, impMin, impMax, neutralMin, neutralMax);
    }
}
