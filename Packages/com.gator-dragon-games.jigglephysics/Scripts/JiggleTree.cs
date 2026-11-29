using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace GatorDragonGames.JigglePhysics {

public class JiggleTree : INativeDisposable {
    public Transform[] bones;
    private unsafe JiggleSimulatedPoint* points => jiggleTreeJobData.points;
    public int pointCount => (int)jiggleTreeJobData.pointCount;

    public Transform[] personalColliderTransforms;
    public JiggleCollider[] personalColliders;

    public event System.Action<JiggleTree> dirtied;
    private List<PointSetCommand> pointSetCommands = new List<PointSetCommand>();

    private struct PointSetCommand {
        public int index;
        public JiggleSimulatedPoint point;
    }
    
    public JiggleSimulatedPoint GetPoint(int index) {
        unsafe {
            return points[index];
        }
    }

    public void SetPointSafe(int index, JiggleSimulatedPoint point) {
        pointSetCommands.Add(new PointSetCommand {
            index = index,
            point = point
        });
    }
    
    public void SetPointImmediate(int index, JiggleSimulatedPoint point) {
        unsafe {
            CopySimulation(ref points[index], point);
            CopyParameters(ref points[index], point.parameters);
        }
    }

    private void OnJigglePoseCompleted() {
        foreach(var pointSetCommand in pointSetCommands) {
            unsafe {
                CopySimulation(ref points[pointSetCommand.index], pointSetCommand.point);
                CopyParameters(ref points[pointSetCommand.index], pointSetCommand.point.parameters);
            }
        }
    }

    public bool dirty { get; private set; }
    public EntityId rootID { get; private set; }

    public void SetDirty() {
        if (dirty) {
            return;
        }
        dirty = true;
        dirtied?.Invoke(this);
    }

    private JiggleTreeJobData jiggleTreeJobData;

    public void GetStruct(out JiggleTreeJobData structOut) {
        structOut = jiggleTreeJobData;
    }

    public void ResetTransformsToRest() {
        unsafe {
            for (var i = 0; i < jiggleTreeJobData.pointCount; i++) {
                var bone = bones[i];
                if (!bone) continue;
                bone.localPosition = jiggleTreeJobData.points[i].restPosition;
                bone.localRotation = jiggleTreeJobData.points[i].restRotation;
            }
        }
    }

    public void Dispose() {
        jiggleTreeJobData.Dispose();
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
        unsafe {
            for(int i=0;i<bonesLength;i++) {
                bones[i].GetLocalPositionAndRotation(out var pos, out var rot);
                jiggleTreeJobData.points[i].restPosition = pos;
                jiggleTreeJobData.points[i].restRotation = rot;
            }
        }
    }

    internal void UpdatePointParameters(int index, JiggleSimulationParameters parameters) {
        unsafe {
            CopyParameters(ref jiggleTreeJobData.points[index], parameters);
        }
    }

    private static void CopySimulation(ref JiggleSimulatedPoint destination, JiggleSimulatedPoint source) {
        destination.position = source.position;
        destination.lastPosition = source.lastPosition;
    }

    private static void CopyParameters(ref JiggleSimulatedPoint destination, JiggleSimulationParameters source) {
        destination.parameters = source;
    }

    public void SetColliderIndexOffset(int offset) {
        jiggleTreeJobData.colliderIndexOffset = (uint)offset;
    }
    
    public void SetTransformIndexOffset(int offset) {
        if (offset < 0) {
            throw new UnityException("JiggleTree.SetTransformIndexOffset: offset must be non-negative");
        }
        jiggleTreeJobData.transformIndexOffset = (uint)offset;
    }

    public JiggleTree(List<Transform> bones, List<JiggleSimulatedPoint> points, List<Transform> personalColliderTransforms, List<JiggleCollider> personalColliders) {
        dirty = false;
        this.bones = bones.ToArray();
        this.personalColliders = personalColliders.ToArray();
        this.personalColliderTransforms = personalColliderTransforms.ToArray();
#if UNITY_6000_4_OR_NEWER
        rootID = bones[0].GetEntityId();
#else
        rootID = bones[0].GetInstanceID();
#endif
        jiggleTreeJobData = new JiggleTreeJobData(rootID, -1, 0, personalColliders.Count, points.ToArray());
    }

    public void Set(List<Transform> bones, List<JiggleSimulatedPoint> points, List<Transform> personalColliderTransforms, List<JiggleCollider> personalColliders) {
        var bonesCount = bones.Count;
        if (bonesCount == this.bones.Length) {
            bones.CopyTo(this.bones);
        } else {
            this.bones = bones.ToArray();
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
        jiggleTreeJobData.Set(rootID, points.ToArray(), pointCount, personalCollidersCount);

        JigglePhysics.JigglePoseCompleted += OnJigglePoseCompleted;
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