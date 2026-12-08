using System.Numerics;

namespace Marionette;

/// <summary>
/// Builds the built-in full humanoid skeleton: 56 bones, VR-grade.
/// Core chain (7) + face (3) + per side: clavicle, 3 arm bones, 15 finger bones,
/// 4 leg bones (23 x 2). Rest pose is a T-pose: arms straight out along +/-X,
/// palms facing down (-Y), character facing +Z, height ~1.81 m at scale 1.
/// </summary>
public static class Humanoid
{
    private enum BendKind { None, Finger, Elbow, Knee, Spine, Jaw, Toe }

    private sealed record Spec(BoneId Id, BoneId? Parent, Vector3 Offset, Vector3? LeafDir = null, BendKind Bend = BendKind.None, Vector3? Twist = null, Vector3? Look = null);

    public const float DefaultScale = 1f;

    public static Skeleton Build(float scale = DefaultScale)
    {
        float s = scale;
        var specs = new List<Spec>(BoneTable.BoneCount);

        // ---------- core chain ----------
        specs.Add(new Spec(BoneId.Hips, null, V(0, 0.95f, 0), Twist: V(0, 1, 0)));
        specs.Add(new Spec(BoneId.Spine, BoneId.Hips, V(0, 0.13f, 0), Bend: BendKind.Spine, Twist: V(0, 1, 0)));
        specs.Add(new Spec(BoneId.Chest, BoneId.Spine, V(0, 0.15f, 0), Bend: BendKind.Spine, Twist: V(0, 1, 0)));
        specs.Add(new Spec(BoneId.UpperChest, BoneId.Chest, V(0, 0.14f, 0), Bend: BendKind.Spine, Twist: V(0, 1, 0)));
        specs.Add(new Spec(BoneId.Neck, BoneId.UpperChest, V(0, 0.11f, 0), Bend: BendKind.Spine, Twist: V(0, 1, 0)));
        specs.Add(new Spec(BoneId.Head, BoneId.Neck, V(0, 0.13f, 0), Bend: BendKind.Spine, Twist: V(0, 1, 0), Look: V(0, 0, 1)));
        specs.Add(new Spec(BoneId.HeadTop, BoneId.Head, V(0, 0.20f, 0), LeafDir: V(0, 1, 0)));

        // ---------- face ----------
        specs.Add(new Spec(BoneId.Jaw, BoneId.Head, V(0, -0.055f, 0.02f), LeafDir: V(0, -1, 0), Bend: BendKind.Jaw));
        specs.Add(new Spec(BoneId.LeftEye, BoneId.Head, V(0.032f, 0.03f, 0.06f), LeafDir: V(0, 0, 1), Look: V(0, 0, 1)));
        specs.Add(new Spec(BoneId.RightEye, BoneId.Head, V(-0.032f, 0.03f, 0.06f), LeafDir: V(0, 0, 1), Look: V(0, 0, 1)));

        // ---------- arms + fingers + legs, both sides ----------
        foreach (var (side, sign) in new[] { (BoneId.LeftShoulder, 1f), (BoneId.RightShoulder, -1f) })
        {
            int sb = (int)side;
            Vector3 armDir = V(sign, 0, 0);

            specs.Add(new Spec((BoneId)sb, BoneId.UpperChest, V(sign * 0.045f, 0.09f, 0), Twist: armDir));
            specs.Add(new Spec((BoneId)(sb + 1), (BoneId)sb, V(sign * 0.145f, -0.01f, 0), Bend: BendKind.Elbow, Twist: armDir));
            specs.Add(new Spec((BoneId)(sb + 2), (BoneId)(sb + 1), V(sign * 0.27f, 0, 0), Bend: BendKind.Elbow, Twist: armDir));
            specs.Add(new Spec((BoneId)(sb + 3), (BoneId)(sb + 2), V(sign * 0.25f, 0, 0), Twist: armDir));

            // fingers: thumb(0) index(1) middle(2) ring(3) little(4), 3 joints each
            Vector3[] knuckle =
            {
                V(sign * 0.020f, -0.020f,  0.030f),   // thumb
                V(sign * 0.085f, -0.012f,  0.020f),   // index
                V(sign * 0.090f, -0.012f,  0.006f),   // middle
                V(sign * 0.087f, -0.012f, -0.008f),   // ring
                V(sign * 0.075f, -0.014f, -0.021f),   // little
            };
            Vector3[][] segments =
            {
                new[] { V(sign*0.025f, -0.005f, 0.025f), V(sign*0.025f, -0.005f, 0.025f), V(sign*0.025f, -0.005f, 0.025f) },
                new[] { V(sign*0.042f, 0, 0), V(sign*0.030f, 0, 0), V(sign*0.022f, 0, 0) },
                new[] { V(sign*0.045f, 0, 0), V(sign*0.032f, 0, 0), V(sign*0.024f, 0, 0) },
                new[] { V(sign*0.043f, 0, 0), V(sign*0.030f, 0, 0), V(sign*0.023f, 0, 0) },
                new[] { V(sign*0.036f, 0, 0), V(sign*0.025f, 0, 0), V(sign*0.020f, 0, 0) },
            };
            for (int f = 0; f < 5; f++)
            {
                int fBase = sb + 4 + f * 3;
                Vector3 parentOffset = knuckle[f];
            for (int j = 0; j < 3; j++)
            {
                BoneId id = (BoneId)(fBase + j);
                Vector3 offset = j == 0 ? parentOffset : segments[f][j - 1];
                Vector3? leaf = j == 2 ? V(sign, 0, 0) : null;
                BoneId parentId = j == 0 ? (BoneId)(sb + 3) /* the hand */ : (BoneId)(id - 1);
                specs.Add(new Spec(id, parentId, offset, leaf, BendKind.Finger, Twist: leaf ?? armDir));
            }
            }

            // legs
            specs.Add(new Spec((BoneId)(sb + 19), BoneId.Hips, V(sign * 0.095f, -0.04f, 0), Bend: BendKind.Knee, Twist: V(0, -1, 0)));
            specs.Add(new Spec((BoneId)(sb + 20), (BoneId)(sb + 19), V(0, -0.43f, 0), Bend: BendKind.Knee, Twist: V(0, -1, 0)));
            specs.Add(new Spec((BoneId)(sb + 21), (BoneId)(sb + 20), V(0, -0.41f, 0), Twist: V(0, -1, 0)));
            specs.Add(new Spec((BoneId)(sb + 22), (BoneId)(sb + 21), V(0, -0.05f, 0.13f), Bend: BendKind.Toe, Twist: V(0, -1, 0)));
        }

        // ---------- instantiate (specs are already parent-first) ----------
        var bones = new Dictionary<BoneId, Bone>(BoneTable.BoneCount);
        var topo = new List<Bone>(BoneTable.BoneCount);
        Bone? root = null;

        foreach (var sp in specs)
        {
            var bone = new Bone(sp.Id, sp.Offset * s);
            bones[sp.Id] = bone;
            topo.Add(bone);
            if (sp.Parent is { } pid)
            {
                var parent = bones[pid];
                bone.Parent = parent;
                parent.Children.Add(bone);
            }
            else root = bone;

            bone.TwistAxisLocal = Vector3.Normalize(sp.Twist ?? Vector3.UnitY);
            bone.LookDirLocal = sp.Look;
        }

        // semantic pass: a bone's direction points toward its CHILD (fall back to the
        // explicit leaf direction, then to its own offset). Bend axes derive from that.
        foreach (var bone in topo)
        {
            var sp = specs[(int)bone.Id];
            Vector3 dir = bone.Children.Count > 0
                ? Vector3.Normalize(bone.Children[0].RestLocalPosition)
                : sp.LeafDir
                  ?? (bone.RestLocalPosition.LengthSquared() > MathX.Epsilon
                      ? Vector3.Normalize(bone.RestLocalPosition)
                      : Vector3.UnitY);
            bone.BoneDirLocal = dir;

            bone.BendAxisLocal = sp.Bend switch
            {
                BendKind.Finger or BendKind.Toe => BendAxisToward(dir, V(0, -1, 0)),   // curl toward palm / ground
                BendKind.Elbow => BendAxisToward(dir, V(0, 0, 1)),                     // flex hand forward
                BendKind.Knee => BendAxisToward(dir, V(0, 0, -1)),                     // flex foot backward
                BendKind.Spine or BendKind.Jaw => V(1, 0, 0),                          // nod / side-lean axis
                _ => null,
            };
        }

        if (root is null) throw new InvalidOperationException("Rig spec had no root bone.");
        return new Skeleton(root, topo);

        static Vector3 V(float x, float y, float z) => new(x, y, z);
        static Vector3 BendAxisToward(Vector3 boneDir, Vector3 curlDir)
        {
            Vector3 axis = Vector3.Cross(boneDir, curlDir);
            return axis.LengthSquared() < MathX.Epsilon ? MathX.AnyPerpendicular(boneDir) : Vector3.Normalize(axis);
        }
    }
}
