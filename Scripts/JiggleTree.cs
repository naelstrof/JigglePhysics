using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace GatorDragonGames.JigglePhysics {

public class JiggleTree : INativeDisposable {
    public Transform[] bones;
    public JiggleSimulatedPoint[] points;
    public Transform[] personalColliderTransforms;
    public JiggleCollider[] personalColliders;

    public event System.Action<JiggleTree> dirtied;
    
    public bool dirty { get; private set; }
    public int rootID { get; private set; }

    public void SetDirty() {
        if (dirty) {
            return;
        }
        dirty = true;
        dirtied?.Invoke(this);
    }

    private bool hasJiggleTreeStruct = false;
    private JiggleTreeJobData jiggleTreeJobData;

    public JiggleTreeJobData GetStruct() {
        if (hasJiggleTreeStruct) {
            return jiggleTreeJobData;
        }

        jiggleTreeJobData = new JiggleTreeJobData(rootID, -1, 0, personalColliders.Length, points);
        hasJiggleTreeStruct = true;
        return jiggleTreeJobData;
    }

    public void ResetTransformsToRest() {
        for(var i=0;i<points.Length;i++) {
            var bone = bones[i];
            if (!bone) continue;
            bone.localPosition = points[i].restPosition;
            bone.localRotation = points[i].restRotation;
        }
    }

    public void Dispose() {
        ResetTransformsToRest();
        if (!hasJiggleTreeStruct) return;
        jiggleTreeJobData.Dispose();
        hasJiggleTreeStruct = false;
    }

    public JobHandle Dispose(JobHandle inputDeps) {
        Dispose();
        return inputDeps;
    }

    /// <summary>
    /// Immediately resamples the rest pose of the bones in the tree. This can be useful if you have modified the bones' transforms on initialization and want to control when the rest pose is sampled.
    /// Not used normally because 0 scale bones get merged, and aren't part of the tree. So we typically want to regenerate the entire tree in that case.
    /// </summary>
    public void ResampleRestPose() {
        var bonesLength = bones.Length;
        for(int i=0;i<bonesLength;i++) {
            bones[i].GetLocalPositionAndRotation(out var pos, out var rot);
            points[i].restPosition = pos;
            points[i].restRotation = rot;
        }
    }

    internal void UpdatePointParameters(int index, JiggleSimulatedPoint parameters) {
        var point = points[index];
        CopyParameters(ref point, parameters);
        points[index] = point;

        if (hasJiggleTreeStruct) {
            unsafe {
                var nativePoint = jiggleTreeJobData.points[index];
                CopyParameters(ref nativePoint, parameters);
                jiggleTreeJobData.points[index] = nativePoint;
            }
        }
    }

    private static void CopyParameters(ref JiggleSimulatedPoint destination, JiggleSimulatedPoint source) {
        destination.rootElasticity = source.rootElasticity;
        destination.angleElasticity = source.angleElasticity;
        destination.angleLimited = source.angleLimited;
        destination.angleLimit = source.angleLimit;
        destination.angleLimitSoften = source.angleLimitSoften;
        destination.lengthElasticity = source.lengthElasticity;
        destination.elasticitySoften = source.elasticitySoften;
        destination.gravityMultiplier = source.gravityMultiplier;
        destination.blend = source.blend;
        destination.airDrag = source.airDrag;
        destination.drag = source.drag;
        destination.ignoreRootMotion = source.ignoreRootMotion;
        destination.collisionRadius = source.collisionRadius;
    }

    public void SetColliderIndexOffset(int offset) {
        if (!hasJiggleTreeStruct) {
            GetStruct();
        }
        jiggleTreeJobData.colliderIndexOffset = (uint)offset;
    }
    
    public void SetTransformIndexOffset(int offset) {
        if (offset < 0) {
            throw new UnityException("JiggleTree.SetTransformIndexOffset: offset must be non-negative");
        }
        if (!hasJiggleTreeStruct) {
            GetStruct();
        }
        jiggleTreeJobData.transformIndexOffset = (uint)offset;
    }

    public JiggleTree(List<Transform> bones, List<JiggleSimulatedPoint> points, List<Transform> personalColliderTransforms, List<JiggleCollider> personalColliders) {
        dirty = false;
        this.bones = bones.ToArray();
        this.points = points.ToArray();
        this.personalColliders = personalColliders.ToArray();
        this.personalColliderTransforms = personalColliderTransforms.ToArray();
#if UNITY_6000_4_OR_NEWER
        rootID = bones[0].GetEntityId();
#else
        rootID = bones[0].GetInstanceID();
#endif
    }

    public void Set(List<Transform> bones, List<JiggleSimulatedPoint> points, List<Transform> personalColliderTransforms, List<JiggleCollider> personalColliders) {
        var bonesCount = bones.Count;
        var pointsCount = points.Count;
        if (bonesCount == this.bones.Length && pointsCount == this.points.Length) {
            bones.CopyTo(this.bones);
            points.CopyTo(this.points);
        } else {
            this.bones = bones.ToArray();
            this.points = points.ToArray();
        }

        var personalColliderTransformsCount = personalColliderTransforms.Count;
        var personalCollidersCount = personalColliders.Count;
        if (personalCollidersCount == this.personalColliders.Length && personalColliderTransformsCount == this.personalColliderTransforms.Length) {
            personalColliders.CopyTo(this.personalColliders);
            personalColliderTransforms.CopyTo(this.personalColliderTransforms);
        } else {
            this.personalColliders = personalColliders.ToArray();
            this.personalColliderTransforms = personalColliderTransforms.ToArray();
        }

#if UNITY_6000_4_OR_NEWER
        rootID = bones[0].GetEntityId();
#else
        rootID = bones[0].GetInstanceID();
#endif
        
        if (hasJiggleTreeStruct) {
            jiggleTreeJobData.Set(rootID, this.points, personalCollidersCount);
        }

        dirty = false;
    }

    private static void DebugDrawSphere(Vector3 origin, float radius, Color color, float duration, int segments = 8) {
        float angleStep = 360f / segments;
        Vector3 prevPoint = Vector3.zero;
        Vector3 currPoint = Vector3.zero;

        // Draw circle in XY plane
        for (int i = 0; i <= segments; i++) {
            float angle = Mathf.Deg2Rad * i * angleStep;
            currPoint = origin + new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0);
            if (i > 0) Debug.DrawLine(prevPoint, currPoint, color, duration);
            prevPoint = currPoint;
        }

        // Draw circle in XZ plane
        for (int i = 0; i <= segments; i++) {
            float angle = Mathf.Deg2Rad * i * angleStep;
            currPoint = origin + new Vector3(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius);
            if (i > 0) Debug.DrawLine(prevPoint, currPoint, color, duration);
            prevPoint = currPoint;
        }

        // Draw circle in YZ plane
        for (int i = 0; i <= segments; i++) {
            float angle = Mathf.Deg2Rad * i * angleStep;
            currPoint = origin + new Vector3(0, Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);
            if (i > 0) Debug.DrawLine(prevPoint, currPoint, color, duration);
            prevPoint = currPoint;
        }
    }

}

}