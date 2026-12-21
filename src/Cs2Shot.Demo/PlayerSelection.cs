using System.Globalization;

namespace Cs2Shot.Demo;

internal readonly record struct PlayerChoice(int Slot, ulong SteamId, string Name, bool Alive);

internal static class PlayerSelection
{
    public static int ResolveSlot(IReadOnlyList<PlayerChoice> players, string? selector, int tick)
    {
        if (string.IsNullOrWhiteSpace(selector))
        {
            foreach (var player in players)
                if (player.Alive) return player.Slot;

            throw new InvalidOperationException($"No live players at tick {tick}.");
        }

        var matches = players.Where(p => p.Name.Equals(selector, StringComparison.OrdinalIgnoreCase)).ToArray();
        if (matches.Length == 0)
        {
            if (ulong.TryParse(selector, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            {
                matches = players.Where(p => number == (ulong)p.Slot ||
                    (p.SteamId != 0 && number == p.SteamId)).ToArray();
            }
            else
            {
                matches = players.Where(p => p.Name.Contains(selector, StringComparison.OrdinalIgnoreCase)).ToArray();
            }
        }

        if (matches.Length == 0)
            throw new InvalidOperationException($"Player '{selector}' unavailable at tick {tick}. Players: {Describe(players)}.");
        if (matches.Length > 1)
            throw new InvalidOperationException($"Ambiguous player '{selector}' at tick {tick}. Use a slot or SteamID64: {Describe(matches)}.");
        if (!matches[0].Alive)
            throw new InvalidOperationException($"Player '{matches[0].Name}' is dead or has no live pawn at tick {tick}.");

        return matches[0].Slot;
    }

    private static string Describe(IEnumerable<PlayerChoice> players) =>
        string.Join(", ", players.Select(p => $"{p.Name} (slot {p.Slot})"));
}
