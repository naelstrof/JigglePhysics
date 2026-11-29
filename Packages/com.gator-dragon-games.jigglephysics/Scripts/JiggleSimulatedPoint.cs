using System;
using Unity.Collections;
using Unity.Mathematics;

namespace GatorDragonGames.JigglePhysics {

public struct JiggleSimulationParameters {
    public float rootElasticity;
    public float angleElasticity;
    public bool angleLimited;
    public float angleLimit;
    public float angleLimitSoften;
    public float lengthElasticity;
    public float elasticitySoften;
    public float gravityMultiplier;
    public float blend;
    public float airDrag;
    public float drag;
    public float ignoreRootMotion;
    public float collisionRadius;
}

public struct JiggleSimulatedPoint {
    // Generated at runtime
    public float3 lastPosition;
    public float3 position;
    public float3 workingPosition;
    public float3 parentPose;
    public float3 pose;
    public float desiredLengthToParent;
    public bool animated;
    public float worldRadius;
    //public float3 debug;

    // Set at initialization
    public float distanceFromRoot;
    public short parentIndex;
    public const int MAX_CHILDREN = 30;
    public FixedList64Bytes<short> childrenIndices;
    public bool hasTransform;
    public float3 restPosition;
    public quaternion restRotation;
    public int childrenCount => childrenIndices.Length;
    
    public JiggleSimulationParameters parameters;

    private static bool GetIsValid(float3 vector) {
        return !float.IsNaN(vector.x) && !float.IsNaN(vector.y) && !float.IsNaN(vector.z);
    }
    private static bool GetIsValid(float value) {
        return !float.IsNaN(value);
    }

    public bool GetIsValid(int pointCount, out string failReason) {
        if (!GetIsValid(lastPosition)) {
            failReason = "lastPosition is NaN";
            return false;
        }
        if (!GetIsValid(position)) {
            failReason = "position is NaN";
            return false;
        }
        if (!GetIsValid(workingPosition)) {
            failReason = "workingPosition is NaN";
            return false;
        }
        if (!GetIsValid(pose)) {
            failReason = "pose is NaN";
            return false;
        }
        if (!GetIsValid(parentPose)) {
            failReason = "parentPose is NaN";
            return false;
        }
        if (!GetIsValid(desiredLengthToParent)) {
            failReason = "desiredLengthToParent is NaN";
            return false;
        }
        if (!GetIsValid(worldRadius)) {
            failReason = "worldRadius is NaN";
            return false;
        }
        if (!GetIsValid(distanceFromRoot)) {
            failReason = "distanceFromRoot is NaN";
            return false;
        }
        if (parentIndex < -1 || parentIndex >= pointCount) {
            failReason = "parentIndex is outside range";
            return false;
        }
        for (int i = 0; i < childrenIndices.Length; i++) {
            int childIndex = childrenIndices[i];
            if (childIndex < 0 || childIndex >= pointCount) {
                failReason = "childrenIndices is outside range";
                return false;
            }
        }
        failReason = "All good!";
        return true;
    }

    public override string ToString() {
        return $"(position: {position},\nlastPosition: {lastPosition},\n" +
               $"workingPosition: {workingPosition},\n" +
               $"parentPose: {parentPose},\npose: {pose},\ndesiredLengthToParent:{desiredLengthToParent},\n" +
               $"animated: {animated},\n parentIndex: {parentIndex},\n " +
               $"children: [{childrenIndices[0]}, ...],\n childrenCount: {childrenIndices.Length},\n hasTransform: {hasTransform})";
    }

    public void Sanitize() {
        if (!GetIsValid(lastPosition)) {
            lastPosition = float3.zero;
        }
        if (!GetIsValid(position)) {
            position = float3.zero;
        }
        if (!GetIsValid(workingPosition)) {
            workingPosition = float3.zero;
        }
        if (!GetIsValid(pose)) {
            pose = float3.zero;
        }
        if (!GetIsValid(parentPose)) {
            parentPose = float3.zero;
        }
        if (!GetIsValid(desiredLengthToParent)) {
            desiredLengthToParent = 0.1f;
        }
        if (!GetIsValid(worldRadius)) {
            worldRadius = 0.1f;
        }
        if (!GetIsValid(distanceFromRoot)) {
            distanceFromRoot = 0.1f;
        }
    }
}

}
