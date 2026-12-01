using UnityEngine;

/// <summary>
/// Pose math that stays inside a character root. World-position round trips are
/// intentionally absent: at large coordinates those reads already lost the
/// millimeters that first-person IK and sights need.
/// </summary>
public static class LocalSpacePose
{
    public static bool TryGetPosition(Transform root, Transform target, out Vector3 rootLocalPosition)
    {
        Matrix4x4 localToRoot;
        if (!TryBuildLocalToRoot(root, target, out localToRoot))
        {
            rootLocalPosition = Vector3.zero;
            return false;
        }

        Vector4 column = localToRoot.GetColumn(3);
        rootLocalPosition = new Vector3(column.x, column.y, column.z);
        return true;
    }

    public static bool TryGetRotation(Transform root, Transform target, out Quaternion rootLocalRotation)
    {
        Matrix4x4 localToRoot;
        if (!TryBuildLocalToRoot(root, target, out localToRoot))
        {
            rootLocalRotation = Quaternion.identity;
            return false;
        }

        rootLocalRotation = localToRoot.rotation;
        return true;
    }

    public static void SetLocalPose(Transform target, Vector3 localPosition, Quaternion localRotation)
    {
        target.localPosition = localPosition;
        target.localRotation = localRotation;
    }

    public static bool SolveTwoBone(
        Transform root,
        Transform upper,
        Transform lower,
        Transform end,
        Vector3 targetRootLocal,
        Vector3 poleRootLocal)
    {
        Vector3 upperPosition;
        Vector3 lowerPosition;
        Vector3 endPosition;
        Quaternion upperRotation;
        Quaternion lowerRotation;
        if (!TryGetPosition(root, upper, out upperPosition) ||
            !TryGetPosition(root, lower, out lowerPosition) ||
            !TryGetPosition(root, end, out endPosition) ||
            !TryGetRotation(root, upper, out upperRotation) ||
            !TryGetRotation(root, lower, out lowerRotation))
        {
            return false;
        }

        Quaternion upperParentRotation = Quaternion.identity;
        if (upper.parent != null && upper.parent != root &&
            !TryGetRotation(root, upper.parent, out upperParentRotation))
        {
            return false;
        }

        Vector3 upperToLower = lowerPosition - upperPosition;
        Vector3 lowerToEnd = endPosition - lowerPosition;
        float upperLength = upperToLower.magnitude;
        float lowerLength = lowerToEnd.magnitude;
        if (upperLength < 0.0001f || lowerLength < 0.0001f)
        {
            return false;
        }

        Vector3 toTarget = targetRootLocal - upperPosition;
        float targetDistance = toTarget.magnitude;
        float reach = upperLength + lowerLength - 0.0001f;
        float minimum = Mathf.Abs(upperLength - lowerLength) + 0.0001f;
        targetDistance = Mathf.Clamp(targetDistance, minimum, reach);
        Vector3 targetDirection = toTarget.sqrMagnitude > 0.0000001f
            ? toTarget / toTarget.magnitude
            : upperToLower / upperLength;

        float cosine = Mathf.Clamp(
            (upperLength * upperLength + targetDistance * targetDistance - lowerLength * lowerLength) /
            (2f * upperLength * targetDistance),
            -1f,
            1f);
        Vector3 poleDirection = poleRootLocal - upperPosition;
        Vector3 bendAxis = Vector3.Cross(targetDirection, poleDirection);
        if (bendAxis.sqrMagnitude < 0.0000001f)
        {
            bendAxis = Vector3.Cross(targetDirection, Vector3.up);
        }

        if (bendAxis.sqrMagnitude < 0.0000001f)
        {
            bendAxis = Vector3.Cross(targetDirection, Vector3.right);
        }

        bendAxis.Normalize();
        Vector3 desiredUpper = Quaternion.AngleAxis(Mathf.Acos(cosine) * Mathf.Rad2Deg, bendAxis) * targetDirection;
        Quaternion upperDelta = Quaternion.FromToRotation(upperToLower / upperLength, desiredUpper);
        Quaternion newUpperRotation = upperDelta * upperRotation;
        upper.localRotation = Quaternion.Inverse(upperParentRotation) * newUpperRotation;

        Vector3 newLowerPosition = upperPosition + desiredUpper * upperLength;
        Vector3 desiredLower = targetRootLocal - newLowerPosition;
        if (desiredLower.sqrMagnitude < 0.0000001f)
        {
            return true;
        }

        desiredLower.Normalize();
        Vector3 currentLower = (upperDelta * lowerToEnd).normalized;
        Quaternion lowerDelta = Quaternion.FromToRotation(currentLower, desiredLower);
        Quaternion newLowerRotation = lowerDelta * (upperDelta * lowerRotation);
        lower.localRotation = Quaternion.Inverse(newUpperRotation) * newLowerRotation;
        return true;
    }

    public static bool TryBuildLocalToRoot(Transform root, Transform target, out Matrix4x4 localToRoot)
    {
        localToRoot = Matrix4x4.identity;
        Transform current = target;
        while (current != null && current != root)
        {
            localToRoot = Matrix4x4.TRS(current.localPosition, current.localRotation, current.localScale) * localToRoot;
            current = current.parent;
        }

        return current == root;
    }
}
