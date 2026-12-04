using System;
using System.Text;

namespace NOVR.Comfort;

// Discovery hints, not a semantic mesh classifier. Unknown or combined geometry
// stays untouched; material sharing does not establish seat ownership.
internal static class SeatCandidatePolicy
{
    internal static bool IsEligible(string? objectName, string? meshName,
        bool nearestPilotIsLocal, bool isSeparateMeshRenderer, int vertexCount,
        float widthMeters, float heightMeters, float depthMeters)
    {
        // The caller must resolve the nearest Pilot ancestor, so another crew
        // member nested below the local pilot cannot inherit its eligibility.
        if (!nearestPilotIsLocal || !isSeparateMeshRenderer || vertexCount < 3 || vertexCount > 30000)
            return false;

        // Use mesh-local axis lengths multiplied by absolute inherited scale,
        // not a world-axis bounding box that changes with aircraft attitude.
        if (!Within(widthMeters, .03f, 1.4f) || !Within(heightMeters, .03f, 2.2f) ||
            !Within(depthMeters, .03f, 1.8f))
            return false;

        return IsSeatIdentifier(objectName) && IsSeatIdentifier(meshName);
    }

    private static bool Within(float value, float minimum, float maximum) =>
        !float.IsNaN(value) && !float.IsInfinity(value) && value >= minimum && value <= maximum;

    private static bool IsSeatIdentifier(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name!.Length > 160)
            return false;
        name = name.Trim();
        if (name.EndsWith("(Clone)", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(0, name.Length - 7).TrimEnd();

        var normalized = new StringBuilder(name.Length);
        foreach (var character in name)
        {
            if (character == ' ' || character == '_' || character == '-')
                continue;
            if (!((character >= 'a' && character <= 'z') || (character >= 'A' && character <= 'Z') ||
                (character >= '0' && character <= '9')))
                return false;
            normalized.Append(char.ToLowerInvariant(character));
        }
        var identifier = normalized.ToString();
        var lod = identifier.LastIndexOf("lod", StringComparison.Ordinal);
        if (lod >= 0 && lod + 3 < identifier.Length)
        {
            for (var i = lod + 3; i < identifier.Length; i++)
                if (identifier[i] < '0' || identifier[i] > '9')
                    return false;
            identifier = identifier.Substring(0, lod);
        }

        // Explicit seat/component names, or aircraft-prefixed seat mesh names
        // (e.g. PB22_EjectionSeat, MiG29_ck_seat) whose prefix does not name a
        // combined cockpit, canopy, frame, floor or instrument mesh.
        if (identifier is "seat" or "ejectionseat" or "fixedseat" or "fixedseatarmor" or
            "pilotseat" or "headrest")
            return true;

        return HasPrefixedSeatSuffix(name);
    }

    private static readonly string[] PrefixedSeatSuffixes =
    {
        "_ejectionseat",
        "_ejection_seat",
        "_ck_seat"
    };

    private static readonly string[] ExcludedPrefixWords =
    {
        "canopy",
        "frame",
        "cockpit",
        "floor",
        "instrument",
        "panel",
        "glass",
        "window",
        "windscreen",
        "windshield",
        "console",
        "fuselage",
        "hud"
    };

    private static bool HasPrefixedSeatSuffix(string validatedName)
    {
        var lower = validatedName.ToLowerInvariant();
        lower = StripTrailingLodSuffix(lower);

        string? prefix = null;
        for (var i = 0; i < PrefixedSeatSuffixes.Length; i++)
        {
            var suffix = PrefixedSeatSuffixes[i];
            if (lower.Length > suffix.Length && lower.EndsWith(suffix, StringComparison.Ordinal))
            {
                prefix = lower.Substring(0, lower.Length - suffix.Length);
                break;
            }
        }
        if (string.IsNullOrEmpty(prefix))
            return false;

        if (IsSeparator(prefix![0]) || IsSeparator(prefix[prefix.Length - 1]))
            return false;

        var compactPrefix = new StringBuilder(prefix.Length);
        for (var i = 0; i < prefix.Length; i++)
        {
            var c = prefix[i];
            if (!IsSeparator(c))
                compactPrefix.Append(c);
        }
        if (compactPrefix.Length == 0)
            return false;

        var compact = compactPrefix.ToString();
        for (var i = 0; i < ExcludedPrefixWords.Length; i++)
        {
            if (compact.IndexOf(ExcludedPrefixWords[i], StringComparison.Ordinal) >= 0)
                return false;
        }
        return true;
    }

    private static string StripTrailingLodSuffix(string lower)
    {
        var end = lower.Length;
        while (end > 0 && lower[end - 1] >= '0' && lower[end - 1] <= '9')
            end--;
        if (end == lower.Length || end < 3)
            return lower;
        if (lower[end - 3] != 'l' || lower[end - 2] != 'o' || lower[end - 1] != 'd')
            return lower;
        end -= 3;
        while (end > 0 && IsSeparator(lower[end - 1]))
            end--;
        return lower.Substring(0, end);
    }

    private static bool IsSeparator(char c) => c == ' ' || c == '_' || c == '-';
}
