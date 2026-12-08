using UnityEngine;

/// <summary>
/// The game's type system, in one place.
///
/// Every UI layer in this project builds itself in code, so there is nowhere to drag a
/// font reference. These load once from Resources/Fonts and are shared by all of them.
///
/// Roles, rather than file names, so a face can be swapped in one spot:
///   Display  - the logo, chapter cards, boss names, round banners. Handwriting is a
///              distressed serif with real lowercase: handsome large, and mush below
///              about 28px, so it is reserved for type read at a glance.
///   Prose    - letters, journal pages, sign text, anything read at length. Strong:
///              a high-contrast serif that stays crisp at small sizes.
///   Heading  - buttons, section headers, interaction prompts. Same face as Prose, so
///              the two never clash inside one panel.
///   Impact   - numbers and short shouts: round counters, kill counts, damage.
///   Label    - small captions, badges and subtitles. The slimmest face here.
///   Accent   - gothic flavour for short stamps like chapter numerals.
///
/// Only Handwriting has true lowercase; the others render lowercase as capitals or
/// small caps. That suits labels and short lines, and it is why Display is kept to
/// headline sizes only - see <see cref="ForSize"/>.
/// </summary>
public static class GameFonts
{
    const string Root = "Fonts/";

    static Font display, prose, heading, impact, label, accent, fallback;

    /// <summary>Logo, chapter cards, boss names, round banners.</summary>
    public static Font Display => display != null ? display : (display = Load("Handwriting"));

    /// <summary>Letters, journal pages, sign text - anything read at length.</summary>
    public static Font Prose => prose != null ? prose : (prose = Load("Strong"));

    /// <summary>Buttons, headers, interaction prompts.</summary>
    public static Font Heading => heading != null ? heading : (heading = Load("Strong"));

    /// <summary>
    /// The size below which Display becomes hard to read. Call sites that pick a font
    /// by size use this, so the rule lives in one place.
    /// </summary>
    public const int DisplayMinSize = 30;

    /// <summary>Display for headline sizes, Heading for anything smaller.</summary>
    public static Font ForSize(int fontSize) => fontSize >= DisplayMinSize ? Display : Heading;

    /// <summary>Counters, numbers, short shouts.</summary>
    public static Font Impact => impact != null ? impact : (impact = Load("CheapPotatoesBlack"));

    /// <summary>Small captions and subtitles.</summary>
    public static Font Label => label != null ? label : (label = Load("CheapPotatoesThin"));

    /// <summary>Gothic stamps - chapter numerals and similar short flourishes.</summary>
    public static Font Accent => accent != null ? accent : (accent = Load("Inquisition"));

    static Font Load(string name)
    {
        var f = Resources.Load<Font>(Root + name);
        if (f != null) return f;

        Debug.LogWarning("[GameFonts] Missing Resources/" + Root + name + " - falling back to the built-in face.");
        return Fallback;
    }

    /// <summary>Last resort, so a missing font never leaves text invisible.</summary>
    public static Font Fallback
    {
        get
        {
            if (fallback != null) return fallback;
            fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (fallback == null) fallback = Resources.GetBuiltinResource<Font>("Arial.ttf");
            return fallback;
        }
    }
}
