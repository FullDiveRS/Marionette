namespace Marionette;

/// <summary>
/// Identifies every bone of the built-in full humanoid rig (58 bones).
/// Mirrors the VR/Mixamo humanoid convention: spine chain, head, face extras,
/// clavicle + 3-segment arms with 15 finger bones per hand, 4-segment legs.
/// </summary>
public enum BoneId
{
    // core chain
    Hips = 0,
    Spine,
    Chest,
    UpperChest,
    Neck,
    Head,
    HeadTop,

    // face
    Jaw,
    LeftEye,
    RightEye,

    // left arm
    LeftShoulder,
    LeftUpperArm,
    LeftLowerArm,
    LeftHand,
    LeftThumb1, LeftThumb2, LeftThumb3,
    LeftIndex1, LeftIndex2, LeftIndex3,
    LeftMiddle1, LeftMiddle2, LeftMiddle3,
    LeftRing1, LeftRing2, LeftRing3,
    LeftLittle1, LeftLittle2, LeftLittle3,

    // left leg
    LeftUpperLeg,
    LeftLowerLeg,
    LeftFoot,
    LeftToe,

    // right arm
    RightShoulder,
    RightUpperArm,
    RightLowerArm,
    RightHand,
    RightThumb1, RightThumb2, RightThumb3,
    RightIndex1, RightIndex2, RightIndex3,
    RightMiddle1, RightMiddle2, RightMiddle3,
    RightRing1, RightRing2, RightRing3,
    RightLittle1, RightLittle2, RightLittle3,

    // right leg
    RightUpperLeg,
    RightLowerLeg,
    RightFoot,
    RightToe,
}

/// <summary>Static tables for <see cref="BoneId"/>: ordering, lookup, friendly aliases.</summary>
public static class BoneTable
{
    /// <summary>All bone ids in enum order (58 total).</summary>
    public static readonly BoneId[] All = (BoneId[])Enum.GetValues(typeof(BoneId));

    /// <summary>Core chain (7) + face (3) + per side (23 x 2): clavicle, 3 arm bones,
    /// 15 finger bones, 4 leg bones.</summary>
    public const int BoneCount = 56;

    private static readonly Dictionary<string, BoneId> Lookup = BuildLookup();

    private static Dictionary<string, BoneId> BuildLookup()
    {
        var map = new Dictionary<string, BoneId>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in All)
            map[id.ToString()] = id;

        // friendly aliases commonly used by AI / VR tooling
        void Add(string alias, BoneId id) => map.TryAdd(alias, id);
        Add("hips", BoneId.Hips); Add("pelvis", BoneId.Hips); Add("root", BoneId.Hips);
        Add("spine", BoneId.Spine); Add("chest", BoneId.Chest); Add("upper_chest", BoneId.UpperChest);
        Add("neck", BoneId.Neck); Add("head", BoneId.Head); Add("head_top", BoneId.HeadTop);
        Add("jaw", BoneId.Jaw); Add("mouth", BoneId.Jaw);
        Add("left_eye", BoneId.LeftEye); Add("right_eye", BoneId.RightEye);
        Add("eye_l", BoneId.LeftEye); Add("eye_r", BoneId.RightEye);

        foreach (var side in new[] { ("left", BoneId.LeftShoulder, Side.L), ("right", BoneId.RightShoulder, Side.R) })
        {
            string s = side.Item1; int sb = (int)side.Item2;
            Add($"{s}_shoulder", (BoneId)sb); Add($"{s}_clavicle", (BoneId)sb); Add($"{s}_collar", (BoneId)sb);
            Add($"{s}_upper_arm", (BoneId)(sb + 1)); Add($"{s}_arm", (BoneId)(sb + 1)); Add($"{s}_upperarm", (BoneId)(sb + 1));
            Add($"{s}_lower_arm", (BoneId)(sb + 2)); Add($"{s}_forearm", (BoneId)(sb + 2)); Add($"{s}_elbow", (BoneId)(sb + 2));
            Add($"{s}_hand", (BoneId)(sb + 3)); Add($"{s}_wrist", (BoneId)(sb + 3));
            for (int f = 0; f < 5; f++)
            {
                string finger = f switch { 0 => "thumb", 1 => "index", 2 => "middle", 3 => "ring", _ => "little" };
                for (int j = 1; j <= 3; j++)
                {
                    Add($"{s}_{finger}{j}", (BoneId)(sb + 4 + f * 3 + j - 1));
                    Add($"{s}_{finger}_{j}", (BoneId)(sb + 4 + f * 3 + j - 1));
                }
            }
            Add($"{s}_upper_leg", (BoneId)(sb + 19)); Add($"{s}_thigh", (BoneId)(sb + 19)); Add($"{s}_upperleg", (BoneId)(sb + 19));
            Add($"{s}_lower_leg", (BoneId)(sb + 20)); Add($"{s}_shin", (BoneId)(sb + 20)); Add($"{s}_knee", (BoneId)(sb + 20)); Add($"{s}_lowerleg", (BoneId)(sb + 20));
            Add($"{s}_foot", (BoneId)(sb + 21)); Add($"{s}_ankle", (BoneId)(sb + 21));
            Add($"{s}_toe", (BoneId)(sb + 22));
        }
        return map;
    }

    private enum Side { L = 0, R = 1 }

    /// <summary>Parses a bone name. Accepts enum names ("LeftLowerArm") and friendly
    /// aliases ("left_forearm", "LEFT FOREARM", ...). Throws on unknown names.</summary>
    public static BoneId Parse(string name)
    {
        string key = name.Trim().Replace(' ', '_').Replace('-', '_');
        if (Lookup.TryGetValue(key, out var id)) return id;
        throw new ArgumentException($"Unknown bone '{name}'. Use rig.BoneNames() to list valid names.");
    }

    public static bool TryParse(string name, out BoneId id)
    {
        try { id = Parse(name); return true; }
        catch (ArgumentException) { id = default; return false; }
    }

    /// <summary>Body group used for coloring / conflict grouping.</summary>
    public static BodyPart Part(BoneId id) => id switch
    {
        BoneId.Hips or BoneId.Spine or BoneId.Chest or BoneId.UpperChest => BodyPart.Core,
        BoneId.Neck or BoneId.Head or BoneId.HeadTop or BoneId.Jaw or BoneId.LeftEye or BoneId.RightEye => BodyPart.Head,
        >= BoneId.LeftShoulder and <= BoneId.LeftLittle3 => BodyPart.LeftArm,
        >= BoneId.LeftUpperLeg and <= BoneId.LeftToe => BodyPart.LeftLeg,
        >= BoneId.RightShoulder and <= BoneId.RightLittle3 => BodyPart.RightArm,
        >= BoneId.RightUpperLeg and <= BoneId.RightToe => BodyPart.RightLeg,
        _ => BodyPart.Core,
    };
}

public enum BodyPart { Core, Head, LeftArm, RightArm, LeftLeg, RightLeg }
