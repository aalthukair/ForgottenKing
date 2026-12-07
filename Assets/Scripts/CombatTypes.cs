using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Elements an enemy can carry. Absorbing corpses banks their element and grants
/// charges of that enemy's stolen signature ability.
/// </summary>
public enum Element
{
    None,
    Shadow,
    Fire,
    Ice,
    Poison,
    Lightning
}

/// <summary>
/// Signature enemy abilities the player steals by absorbing fallen enemies.
/// </summary>
public enum EnemyAbilityType
{
    None = 0,
    SoldierDashSlash = 1,
    SlimeLeapSlam = 2,
    RatBurrowAmbush = 3,
    BatFlightSwoop = 4
}

/// <summary>
/// Central metadata, colours, descriptions, and crisp pixel-art icons for stolen enemy abilities.
/// </summary>
public static class EnemyAbilityCatalog
{
    /// <summary>Ordered clockwise starting from the top (12 o'clock) of the radial wheel.</summary>
    public static readonly EnemyAbilityType[] AllAbilities =
    {
        EnemyAbilityType.SoldierDashSlash,
        EnemyAbilityType.BatFlightSwoop,
        EnemyAbilityType.SlimeLeapSlam,
        EnemyAbilityType.RatBurrowAmbush
    };

    static readonly Dictionary<EnemyAbilityType, Sprite> cachedIcons = new Dictionary<EnemyAbilityType, Sprite>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStaticState()
    {
        cachedIcons.Clear();
    }

    public static string DisplayName(EnemyAbilityType ability)
    {
        switch (ability)
        {
            case EnemyAbilityType.SoldierDashSlash: return "DASH SLASH";
            case EnemyAbilityType.SlimeLeapSlam:    return "LEAP SLAM";
            case EnemyAbilityType.RatBurrowAmbush:  return "BURROW AMBUSH";
            case EnemyAbilityType.BatFlightSwoop:   return "FLIGHT SWOOP";
            default:                                return "NO POWER";
        }
    }

    public static string SourceEnemyName(EnemyAbilityType ability)
    {
        switch (ability)
        {
            case EnemyAbilityType.SoldierDashSlash: return "SOLDIER";
            case EnemyAbilityType.SlimeLeapSlam:    return "SLIME";
            case EnemyAbilityType.RatBurrowAmbush:  return "RAT";
            case EnemyAbilityType.BatFlightSwoop:   return "BAT";
            default:                                return string.Empty;
        }
    }

    public static string Description(EnemyAbilityType ability)
    {
        switch (ability)
        {
            case EnemyAbilityType.SoldierDashSlash:
                return "Shadow dash-slash that cleaves straight through enemies.";
            case EnemyAbilityType.SlimeLeapSlam:
                return "Vault up and slam down in a heavy venom shockwave.";
            case EnemyAbilityType.RatBurrowAmbush:
                return "Tunnel underground invulnerably, then burst up to ambush.";
            case EnemyAbilityType.BatFlightSwoop:
                return "Fly freely through platforms — press again to dive-swoop.";
            default:
                return "Hold E near a fallen enemy to steal its power.";
        }
    }

    public static Color ColorOf(EnemyAbilityType ability)
    {
        switch (ability)
        {
            case EnemyAbilityType.SoldierDashSlash: return new Color(0.66f, 0.42f, 1.00f);
            case EnemyAbilityType.SlimeLeapSlam:    return new Color(0.48f, 0.96f, 0.28f);
            case EnemyAbilityType.RatBurrowAmbush:  return new Color(1.00f, 0.52f, 0.18f);
            case EnemyAbilityType.BatFlightSwoop:   return new Color(1.00f, 0.88f, 0.30f);
            default:                                return new Color(0.75f, 0.75f, 0.82f);
        }
    }

    /// <summary>Matches each stolen ability to the colour-coded bar art already wired on ElementWheel.</summary>
    public static Element WheelBarElement(EnemyAbilityType ability)
    {
        switch (ability)
        {
            case EnemyAbilityType.SoldierDashSlash: return Element.Shadow;
            case EnemyAbilityType.SlimeLeapSlam:    return Element.Poison;
            case EnemyAbilityType.RatBurrowAmbush:  return Element.Fire;
            case EnemyAbilityType.BatFlightSwoop:   return Element.Lightning;
            default:                                return Element.None;
        }
    }

    /// <summary>Returns a crisp 32x32 point-filtered pixel-art emblem for the ability.</summary>
    public static Sprite GetIcon(EnemyAbilityType ability)
    {
        if (ability == EnemyAbilityType.None) return null;
        if (cachedIcons.TryGetValue(ability, out var existing) && existing != null) return existing;

        string[] grid = GetPixelPattern(ability);
        Color primary = ColorOf(ability);
        Color bright = Color.Lerp(primary, Color.white, 0.55f);
        Color deep = Color.Lerp(primary, new Color(0.08f, 0.06f, 0.12f, 1f), 0.52f);
        Color outline = new Color(0.07f, 0.06f, 0.10f, 1f);
        Color steel = new Color(0.92f, 0.94f, 1.00f, 1f);

        const int size = 16;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave
        };

        var clear = new Color(0f, 0f, 0f, 0f);
        for (int y = 0; y < size; y++)
        {
            string row = grid[size - 1 - y];
            for (int x = 0; x < size; x++)
            {
                char ch = x < row.Length ? row[x] : '.';
                Color c = clear;
                switch (ch)
                {
                    case 'o': c = outline; break;
                    case 'd': c = deep; break;
                    case 'p': c = primary; break;
                    case 'b': c = bright; break;
                    case 'w': c = steel; break;
                }
                tex.SetPixel(x, y, c);
            }
        }
        tex.Apply();

        var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        sprite.hideFlags = HideFlags.DontSave;
        cachedIcons[ability] = sprite;
        return sprite;
    }

    static string[] GetPixelPattern(EnemyAbilityType ability)
    {
        switch (ability)
        {
            case EnemyAbilityType.SoldierDashSlash:
                // Sweeping violet-steel katana dash slash
                return new[]
                {
                    "..........oooo..",
                    "........oobwwo..",
                    "......oobwwwpo..",
                    ".....oobwwpppo..",
                    "....obwwppddo...",
                    "...obwwppdo.....",
                    "..obwwppdo..oo..",
                    "..obwppdo..obpo.",
                    ".obwppdo..obppo.",
                    ".obppdo.oobppdo.",
                    "..obdo.obwppdo..",
                    "..oowwobwppdo...",
                    ".ooowwwppddo....",
                    ".oooddppddo.....",
                    "..oooooooo......",
                    "................"
                };

            case EnemyAbilityType.SlimeLeapSlam:
                // Diving venom slime impact shockwave
                return new[]
                {
                    "......oooo......",
                    ".....obppbo.....",
                    "....obppppbo....",
                    "....opwppwpo....",
                    "....oppppppo....",
                    ".....odppdo.....",
                    "......oddo......",
                    ".....oo..oo.....",
                    "....opboobpo....",
                    "..ooopbbbbpooo..",
                    ".obppppbbppppbo.",
                    "obppdppppppdppbo",
                    "opdd..oooo..ddpo",
                    ".oo..obbbbo..oo.",
                    ".....oooooo.....",
                    "................"
                };

            case EnemyAbilityType.RatBurrowAmbush:
                // Underground tunnel mound with bursting ambush claws
                return new[]
                {
                    "....oo....oo....",
                    "...obwo..owbo...",
                    "...obwpoopwbo...",
                    "..ooobwppwbooo..",
                    ".obwo.opbo.owbo.",
                    ".obwpo.oo.opwbo.",
                    "..opppo..opppo..",
                    "...opppbbpppo...",
                    "..ooppbbbbppoo..",
                    ".obppppwwppppbo.",
                    "obppdppppppdppbo",
                    "odddddppppdddddo",
                    "odddooddddoooddo",
                    "oooooooooooooooo",
                    "................",
                    "................"
                };

            case EnemyAbilityType.BatFlightSwoop:
                // Spread bat wings diving downward with glowing eyes
                return new[]
                {
                    "oo............oo",
                    "oboo........oobo",
                    "obpboo....oobpbo",
                    "obppboooooobppbo",
                    ".obpppbppbpppbo.",
                    ".odpppbwwbpppdo.",
                    "..odpppwwpppdo..",
                    "..oodppwwppdoo..",
                    "...ooppbbppoo...",
                    "....oobwwboo....",
                    ".....obwwbo.....",
                    ".....ooppoo.....",
                    "......oppo......",
                    "......obbo......",
                    ".......oo.......",
                    "................"
                };

            default:
                return new[]
                {
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................",
                    "................"
                };
        }
    }
}

/// <summary>One instance of damage being dealt.</summary>
public struct DamageInfo
{
    public float amount;
    /// <summary>Where the blow came from, used to work out which way to knock the victim.</summary>
    public Vector3 sourcePoint;
    public float knockback;
    public bool isCritical;
    public GameObject attacker;

    /// <summary>-1 or +1: the horizontal direction the victim should be pushed.</summary>
    public int PushDirection(Vector3 victimPosition)
    {
        float dx = victimPosition.x - sourcePoint.x;
        if (Mathf.Abs(dx) < 0.001f) return 1;
        return dx > 0f ? 1 : -1;
    }
}

/// <summary>
/// The colour each element reads as. One place, so the corpse glow, the rising motes and
/// the absorb stream always agree about what "Poison" looks like.
/// </summary>
public static class ElementColors
{
    public static Color Of(Element e)
    {
        switch (e)
        {
            case Element.Shadow:    return new Color(0.62f, 0.38f, 1.00f);
            case Element.Fire:      return new Color(1.00f, 0.45f, 0.12f);
            case Element.Ice:       return new Color(0.40f, 0.82f, 1.00f);
            case Element.Poison:    return new Color(0.52f, 0.95f, 0.26f);
            case Element.Lightning: return new Color(1.00f, 0.92f, 0.32f);
            default:                return new Color(0.85f, 0.85f, 0.90f);
        }
    }
}

/// <summary>Anything an attack hitbox can hurt.</summary>
public interface IDamageable
{
    void TakeDamage(DamageInfo info);
    bool IsDead { get; }
    Transform Transform { get; }
    /// <summary>Which way this thing is facing, so attacks from behind can crit.</summary>
    int Facing { get; }
}
