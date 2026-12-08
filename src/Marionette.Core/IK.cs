using System.Numerics;

namespace Marionette;

/// <summary>
/// Analytic two-bone IK (arm: shoulder+elbow+wrist, leg: hip+knee+ankle).
/// The pole vector is the direction the mid joint (elbow/knee) displaces toward,
/// relative to the straight root-to-target line. Bone orientation is built with a
/// look rotation plus a twist correction that aligns each bone's semantic bend
/// axis with the hinge plane, giving natural elbows and knees.
/// </summary>
public static class TwoBoneIK
{
    public readonly record struct Solution(
        Quaternion RootWorldRotation,
        Quaternion MidWorldRotation,
        Vector3 BendPosition,
        bool Clamped);

    /// <param name="rootPos">Current world position of the chain root (shoulder/hip).</param>
    /// <param name="midPos">Current world position of the mid joint (elbow/knee).</param>
    /// <param name="endPos">Current world position of the end effector (wrist/ankle).</param>
    /// <param name="upperRestDir">Bone direction of the upper bone at rest (world-frame constant).</param>
    /// <param name="lowerRestDir">Bone direction of the lower bone at rest.</param>
    /// <param name="upperBendAxis">Bend axis of the upper bone at rest.</param>
    /// <param name="lowerBendAxis">Bend axis of the lower bone at rest.</param>
    /// <param name="poleDir">Where the mid joint should displace toward (e.g. elbows down-back).</param>
    /// <param name="alignSign">+1 to align bend axes with the hinge plane normal (arms),
    /// -1 to anti-align (legs: avoids a 180-degree shin twist).</param>
    public static Solution Solve(
        Vector3 rootPos, Vector3 midPos, Vector3 endPos, Vector3 targetPos,
        Vector3 upperRestDir, Vector3 lowerRestDir,
        Vector3 upperBendAxis, Vector3 lowerBendAxis,
        Vector3 poleDir, float alignSign = 1f, float softness = 0.99f)
    {
        float upperLen = MathF.Max(Vector3.Distance(rootPos, midPos), MathX.Epsilon);
        float lowerLen = MathF.Max(Vector3.Distance(midPos, endPos), MathX.Epsilon);

        Vector3 toTarget = targetPos - rootPos;
        float dist = toTarget.Length();
        bool clamped = false;
        float maxReach = (upperLen + lowerLen) * softness;
        if (dist > maxReach)
        {
            toTarget *= maxReach / MathF.Max(dist, MathX.Epsilon);
            dist = maxReach;
            clamped = true;
        }
        if (dist < MathX.Epsilon)
        {
            toTarget = upperRestDir * 0.01f;
            dist = 0.01f;
        }
        Vector3 axis = toTarget / dist;

        // pole perpendicular to the root->target axis
        Vector3 pole = MathX.PerpendicularComponent(poleDir, axis);
        if (pole.LengthSquared() < 1e-4f) pole = MathX.AnyPerpendicular(axis);
        pole = Vector3.Normalize(pole);

        // analytic mid-joint position (law of cosines)
        float d1 = (upperLen * upperLen - lowerLen * lowerLen + dist * dist) / (2f * dist);
        d1 = Math.Clamp(d1, 0f, dist);
        float h = MathF.Sqrt(MathF.Max(0f, upperLen * upperLen - d1 * d1));
        Vector3 bendPos = rootPos + axis * d1 + pole * h;

        // hinge plane normal (rotating around it moves a bone tip toward the pole)
        Vector3 hinge = Vector3.Normalize(Vector3.Cross(axis, pole));
        Vector3 desiredBend = hinge * alignSign;

        // ---- upper bone ----
        Vector3 upperDir = Vector3.Normalize(bendPos - rootPos);
        Quaternion qRoot = MathX.LookRotation(upperDir, pole) * MathX.FromToRotation(upperRestDir, Vector3.UnitZ);
        qRoot = TwistCorrect(qRoot, upperBendAxis, desiredBend, upperDir);

        // ---- lower bone: point from the solved mid joint at the TARGET ----
        Vector3 lowerDir = Vector3.Normalize(targetPos - bendPos);
        Quaternion qMid = MathX.LookRotation(lowerDir, pole) * MathX.FromToRotation(lowerRestDir, Vector3.UnitZ);
        qMid = TwistCorrect(qMid, lowerBendAxis, desiredBend, lowerDir);

        return new Solution(qRoot, qMid, bendPos, clamped);
    }

    private static Quaternion TwistCorrect(Quaternion q, Vector3 restBendAxis, Vector3 desiredBend, Vector3 ownDir)
    {
        Vector3 curBend = Vector3.Transform(restBendAxis, q);
        if (curBend.LengthSquared() < 1e-6f || desiredBend.LengthSquared() < 1e-6f) return q;
        float err = MathX.SignedAngle(curBend, desiredBend, ownDir);
        if (float.IsNaN(err)) return q;
        return Quaternion.CreateFromAxisAngle(ownDir, err) * q;
    }
}

/// <summary>
/// FABRIK solver for arbitrary parent-child chains (spine bends, tentacle-like
/// motions). Operates on world positions, then converts to minimal-swing deltas.
/// </summary>
public static class FabrikIK
{
    /// <summary>Solves a chain of bones (must be parent-child contiguous, bones[0] = root).
    /// Returns the solved world positions. Writes nothing by itself.</summary>
    public static Vector3[] SolvePositions(IReadOnlyList<Bone> chain, Vector3 target, int iterations = 12, float tolerance = 1e-3f)
    {
        int n = chain.Count;
        var pos = new Vector3[n];
        float[] lengths = new float[n - 1];
        for (int i = 0; i < n; i++) pos[i] = chain[i].WorldPosition;
        for (int i = 0; i < n - 1; i++) lengths[i] = MathF.Max(Vector3.Distance(chain[i].WorldPosition, chain[i + 1].WorldPosition), MathX.Epsilon);

        Vector3 rootPos = pos[0];
        float total = 0f; foreach (var l in lengths) total += l;

        for (int iter = 0; iter < iterations; iter++)
        {
            if (Vector3.Distance(pos[n - 1], target) < tolerance) break;

            // backward
            pos[n - 1] = target;
            for (int i = n - 2; i >= 0; i--)
                pos[i] = pos[i + 1] + Vector3.Normalize(pos[i] - pos[i + 1]) * lengths[i];

            // forward
            pos[0] = rootPos;
            for (int i = 1; i < n; i++)
                pos[i] = pos[i - 1] + Vector3.Normalize(pos[i] - pos[i - 1]) * lengths[i];

            if ((pos[n - 1] - target).Length() > total * 1.5f) break; // unreachable, converged to stretch
        }
        return pos;
    }

    /// <summary>Applies solved positions to the chain as minimal-swing delta rotations.
    /// Call after <see cref="SolvePositions"/>, then Skeleton.Update().</summary>
    public static void Apply(IReadOnlyList<Bone> chain, Vector3[] solvedPositions)
    {
        for (int i = 1; i < chain.Count; i++)
        {
            var bone = chain[i];
            var parent = bone.Parent ?? chain[i - 1];
            Vector3 oldDir = Vector3.Transform(bone.BoneDirLocal, bone.WorldRotation);
            Vector3 newDir = solvedPositions[i] - solvedPositions[i - 1];
            if (oldDir.LengthSquared() < MathX.Epsilon || newDir.LengthSquared() < MathX.Epsilon) continue;
            Quaternion swing = MathX.FromToRotation(oldDir, newDir);
            Quaternion newWorld = swing * bone.WorldRotation;
            bone.DeltaRotation = Quaternion.Inverse(parent.WorldRotation) * newWorld;
        }
    }
}
