using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace GatorDragonGames.JigglePhysics {

[StructLayout(LayoutKind.Sequential)]
public unsafe struct JiggleTreeJobData : INativeDisposable {
    public EntityId rootID;
    public uint pointCount;
    public uint transformIndexOffset;
    public uint colliderIndexOffset;
    public uint colliderCount;
    
    public int2 minExtentPosition;
    public int2 maxExtentPosition;

    public Bounds bounds;
    
    public JigglePoint* points;
    public const int MAX_POINTS = 2048;

    public JiggleTreeJobData(EntityId rootID, int transformIndexOffset, int colliderIndexOffset, int colliderCount, JigglePoint[] inputPoints) {
        this.rootID = rootID;
        pointCount = (uint)Mathf.Min(inputPoints.Length, MAX_POINTS);
        this.colliderIndexOffset = (uint)colliderIndexOffset;
        this.transformIndexOffset = (uint)transformIndexOffset;
        this.colliderCount = (uint)colliderCount;
        points = (JigglePoint*)UnsafeUtility.Malloc(
            sizeof(JigglePoint) * MAX_POINTS,
            UnsafeUtility.AlignOf<JigglePoint>(),
            Allocator.Persistent
        );
        fixed (JigglePoint* src = inputPoints) {
            UnsafeUtility.MemCpy(points, src, sizeof(JigglePoint) * pointCount);
        }

        minExtentPosition = new int2(0);
        maxExtentPosition = new int2(0);
        bounds = new Bounds();
    }

    public void Set(EntityId newRootID, JigglePoint[] inputPoints, int pointCount, int colliderCount) {
        this.colliderCount = (uint)colliderCount;
        this.pointCount = (uint)Mathf.Min(pointCount, MAX_POINTS);
        rootID = newRootID;
        fixed (JigglePoint* src = inputPoints) {
            UnsafeUtility.MemCpy(points, src, sizeof(JigglePoint) * pointCount);
        }
    }

    public void Dispose() {
        if (points != null) {
            JigglePhysics.FreeOnComplete((IntPtr)points);
            points = null;
        }
        pointCount = 0;
    }

    internal void DisposeImmediate() {
        if (points != null) {
            UnsafeUtility.Free(points, Allocator.Persistent);
            points = null;
        }
        pointCount = 0;
    }

    public JobHandle Dispose(JobHandle inputDeps) {
        Dispose();
        return inputDeps;
    }

    public void OnDrawGizmosSelected() {
        for (int i = 0; i < pointCount; i++) {
            var point = points[i];
            if (point.hasTransform) {
                Gizmos.DrawWireSphere(point.verlet.position, point.worldRadius);
            } else {
                if (point.parentIndex == -1) {
                    Gizmos.color = Color.magenta;
                    Gizmos.DrawWireSphere(point.pose, 0.05f);
                } else {
                    Gizmos.color = Color.magenta;
                    Gizmos.DrawWireSphere(point.verlet.position, 0.05f);
                }
            }
            if (point.childrenCount != 0) {
                var child = points[point.childrenIndices[0]];
                Gizmos.color = Color.cyan;
                Gizmos.DrawLine(point.verlet.position, child.verlet.position);
            }
        }
    }

    public void Sanitize() {
        for (int i = 0; i < pointCount; i++) {
            points[i].Sanitize();
        }
    }

    public bool GetIsValid(out string failReason) {
        if (pointCount == 0 || pointCount > MAX_POINTS) {
            failReason = $"Invalid point count {pointCount}";
            return false;
        }
        if (points == null) {
            failReason = "Points pointer is null";
            return false;
        }
        for (int i = 0; i < pointCount; i++) {
            var point = points[i];
            if (!point.GetIsValid((int)pointCount, out failReason)) {
                return false;
            }
        }

        failReason = "All good!";
        return true;
    }
}
}