using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace GatorDragonGames.JigglePhysics {

[StructLayout(LayoutKind.Sequential)]
public struct JigglePointVerlet {
    public float3 lastPosition;
    public float3 position;
}

[StructLayout(LayoutKind.Sequential)]
public struct JigglePointParameters {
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

[StructLayout(LayoutKind.Sequential)]
public struct JigglePoint {
#if UNITY_6000_4_OR_NEWER
    public EntityId transformId;
#else
    public int transformId;
#endif
    // Generated at runtime
    public JigglePointVerlet verlet;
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
    
    public JigglePointParameters parameters;

    private static bool GetIsValid(float3 vector) {
        return !float.IsNaN(vector.x) && !float.IsNaN(vector.y) && !float.IsNaN(vector.z);
    }
    private static bool GetIsValid(float value) {
        return !float.IsNaN(value);
    }

    public bool GetIsValid(int pointCount, out string failReason) {
        if (!GetIsValid(verlet.lastPosition)) {
            failReason = "lastPosition is NaN";
            return false;
        }
        if (!GetIsValid(verlet.position)) {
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
        return $"(position: {verlet.position},\nlastPosition: {verlet.lastPosition},\n" +
               $"workingPosition: {workingPosition},\n" +
               $"parentPose: {parentPose},\npose: {pose},\ndesiredLengthToParent:{desiredLengthToParent},\n" +
               $"animated: {animated},\n parentIndex: {parentIndex},\n " +
               $"children: [{childrenIndices[0]}, ...],\n childrenCount: {childrenIndices.Length},\n hasTransform: {hasTransform})";
    }

    public void Sanitize() {
        if (!GetIsValid(verlet.lastPosition)) {
            verlet.lastPosition = float3.zero;
        }
        if (!GetIsValid(verlet.position)) {
            verlet.position = float3.zero;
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
