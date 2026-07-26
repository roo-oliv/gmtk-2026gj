namespace Gmtk2026.Gameplay.Generation;

/// <summary>
/// What the tutorial room teaches, in what order, and WHAT IT PUTS IN FRONT OF HER TO PRACTISE ON.
///
/// <para><b>Each entry is a station, not a caption.</b> The room used to be a flat hall with five signs on
/// the wall — which taught nothing, because reading "JUMP" and jumping are different acts and only the
/// second one sticks. Every entry now carries a <see cref="TutorialProp"/>: the thing the key is FOR is
/// standing right there, and in the cases that matter it is in the way. A player who does not work out
/// SPACE does not get past the step, so the tutorial cannot be walked through inattentively.</para>
///
/// <para><b>Ordered by the route AND by dependency.</b> She spawns at the left and walks right, so the first
/// thing she needs is the thing she meets first — but the order also builds: move, then jump, then the three
/// attacks (each one harder to aim than the last), then the menus, then healing, which is the only lesson
/// that spends a resource and so goes last. R comes FIRST, before she can have got anything wrong, because
/// it is the way out of a tutorial she has managed to strand herself in.</para>
///
/// <para><b><see cref="Entry.Span"/> is the station's own stretch of floor</b>, in cells. It lives here
/// rather than in <c>TutorialRoom</c> because the room's total width is derived from the sum: the room ends
/// where the last station does, and adding a station lengthens the room instead of crowding the others. It is
/// also what keeps the WIDE rows from colliding: a station's caption and key row are both centred on its
/// marker, so as long as each row fits inside its own span with a few cells to spare, no two neighbours can
/// touch — which is why the rows that grew an alternate binding grew their span with them.</para>
///
/// <para><b>A station shows EVERY binding, and the punctuation carries the meaning</b>: a <see cref="Or"/>
/// between two caps means "either of these", a <see cref="Plus"/> means "these two together". Separators are
/// drawn BETWEEN caps rather than as glyphs inside one, because a cap is a picture of a key and there is no
/// key on the player's desk with a slash printed on it — the sign showing "ESC P" on one cap was inviting
/// exactly that misreading.</para>
/// </summary>
public static class TutorialLegend
{
    /// <summary>The apparatus a station puts on the floor. <c>TutorialRoom</c> carves the terrain ones and
    /// places markers for the rest; nothing here knows about entities.</summary>
    public enum TutorialProp
    {
        /// <summary>Nothing to practise on — the key does something she can just try (R, the menus).</summary>
        None,

        /// <summary>A solid block across the floor, taller than a walk and well under a jump. THE GATE for
        /// the jump lesson: there is no way past it but over.</summary>
        JumpStep,

        /// <summary>Six skulls already dead, lying on the floor to be smashed. Deliberately NOT a gate — the
        /// forward swing is the one control a player will already have tried, so this station is a toy that
        /// confirms the button rather than a wall that demands it.</summary>
        SkullPile,

        /// <summary>A skull hanging in the air above her head: out of reach of a forward swing, inside the
        /// reach of an upward one.</summary>
        FloatingSkull,

        /// <summary>A skeleton sealed in a pocket under the floor, under a one-way plate she stands on. She
        /// can see it, walk over it, and only reach it by leaving the ground and swinging down — which is
        /// also the move that pogoes her back up off the hit.</summary>
        PitSkeleton,

        /// <summary>Blue flames on the floor: one heart's worth, for the healing lesson.</summary>
        Flames,
    }

    /// <summary>
    /// An arrow key — the one thing on these signs the FONT cannot draw. PixelOperator8 carries 101 glyphs
    /// and U+2190..2193 are not among them, and there is no .ttf in the repo to re-rasterise from, so the
    /// arrows are named here and <c>TutorialSignSystem</c> paints them as pixel grids (the
    /// <c>ItemIcons</c> idiom) on the cap face where a letter would have gone.
    /// </summary>
    public enum ArrowGlyph { None, Left, Right, Up, Down }

    /// <summary>One thing in a station's key row: a key CAP (a white face with a glyph on it) or a SEPARATOR
    /// (bare punctuation, no cap, drawn in the gap between two caps).</summary>
    public readonly record struct KeyItem(string Text, ArrowGlyph Arrow, bool Separator);

    /// <summary>A cap with a font glyph on it — a letter, or a word like SPACE.</summary>
    public static KeyItem Key(string glyph) => new(glyph, ArrowGlyph.None, false);

    /// <summary>A cap with an arrow on it.</summary>
    public static KeyItem Key(ArrowGlyph arrow) => new("", arrow, false);

    /// <summary>"either of these bindings".</summary>
    public static readonly KeyItem Or = new("/", ArrowGlyph.None, true);

    /// <summary>"these two keys together".</summary>
    public static readonly KeyItem Plus = new("+", ArrowGlyph.None, true);

    /// <summary>A station: the caption, the row of caps and separators under it, what it puts on the floor,
    /// and how many cells of room it gets.</summary>
    public readonly record struct Entry(string Caption, KeyItem[] Row, TutorialProp Prop, int Span);

    /// <summary>
    /// The course, left to right. Spans are sized to the prop AND to the row, not uniform: the jump step and
    /// the flame row need floor either side of them, a sign with nothing under it needs only enough width
    /// that its caption and caps clear its neighbours'.
    ///
    /// <para>The rows carrying an alternate binding are the wide ones — ATTACK DOWN is five caps and two
    /// separators, about 181 world px — so MOVE went 16 -> 18 cells and ATTACK DOWN 22 -> 26, which is the
    /// row's own width plus three cells of air. Widening is free: the room's length is the sum of the spans,
    /// so a longer row lengthens the tutorial rather than crowding the station next door.</para>
    /// </summary>
    public static readonly Entry[] Entries =
    [
        new("RESTART THE RUN", [Key("R")], TutorialProp.None, 18),
        new("MOVE", [Key("A"), Key("D"), Or, Key(ArrowGlyph.Left), Key(ArrowGlyph.Right)],
            TutorialProp.None, 18),
        new("JUMP", [Key("SPACE")], TutorialProp.JumpStep, 24),
        new("ATTACK", [Key("J"), Or, Key("X")], TutorialProp.SkullPile, 22),
        new("ATTACK UP", [Key("W"), Key("J"), Or, Key(ArrowGlyph.Up), Key("X")],
            TutorialProp.FloatingSkull, 20),
        new("ATTACK DOWN",
            [Key("SPACE"), Plus, Key("S"), Key("J"), Or, Key(ArrowGlyph.Down), Key("X")],
            TutorialProp.PitSkeleton, 26),
        new("MENU", [Key("ESC"), Or, Key("P")], TutorialProp.None, 20),
        new("INVENTORY", [Key("I")], TutorialProp.None, 16),
        new("MAP", [Key("M")], TutorialProp.None, 14),
        // Two caps and a separator is ~61px of row (20 + 8 + 5 + 8 + 20), so 61 + 24 = 85 <= 28*8 = 224:
        // the span the FLAME ROW needs is already several times what the wider key row does, and widening
        // it further would only push the exit shaft further right for nothing.
        new("HOLD TO HEAL", [Key("H"), Or, Key("Z")], TutorialProp.Flames, 28),
    ];

    /// <summary>Which station teaches healing — the one the heal gate demands. Derived rather than written
    /// down, so reordering the course cannot leave the gate pointing at the wrong sign.</summary>
    public static int HealIndex
    {
        get
        {
            for (var i = 0; i < Entries.Length; i++)
                if (Entries[i].Prop == TutorialProp.Flames) return i;
            return -1;
        }
    }

    /// <summary>Total cells of course the stations occupy — the room's width is derived from this.</summary>
    public static int CourseCells
    {
        get
        {
            var total = 0;
            foreach (var entry in Entries) total += entry.Span;
            return total;
        }
    }
}
