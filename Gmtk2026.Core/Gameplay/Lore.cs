using System;
using System.Collections.Generic;

namespace Gmtk2026.Gameplay;

/// <summary>
/// The game's premise, in the player's words rather than the code's — and in ONE place, because it is shown
/// in two: the Necromancer's intro dialog (on entering every world) and the menu's Controls page (whenever
/// she wants reminding). Two copies of a paragraph is two paragraphs that will eventually disagree.
/// </summary>
public static class Lore
{
    /// <summary>
    /// What the Necromancer has done and what to do about it. Deliberately one paragraph of plain sentences:
    /// it is read once at speed, over a frozen world, by someone who wants to start playing.
    /// </summary>
    public const string CountdownSpell =
        "The Necromancer used the COUNTDOWN SPELL! Now every 100 seconds 25% of enemies are sacrificed " +
        "so the undead army get's 25% stronger! Beat the Necromancer to teleport to the next world, but " +
        "be careful, each world has more and stronger enemies too, so gather some loot and get strong " +
        "each world!";

    /// <summary>
    /// Greedy word wrap to a pixel width, using whatever measuring function the caller has to hand.
    ///
    /// <para>Measured rather than counted, because the game font is PROPORTIONAL (advances run 4-9px) — the
    /// same reason the Controls page draws one text entity per column instead of padding with spaces. A
    /// character count would wrap "MMM" and "iii" at the same place and only one of them would fit.</para>
    /// </summary>
    public static List<string> Wrap(string text, Func<string, float> measure, float maxWidth)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && measure(candidate) > maxWidth)
            {
                lines.Add(line);
                line = word;
            }
            else line = candidate;
        }
        if (line.Length > 0) lines.Add(line);
        return lines;
    }
}
