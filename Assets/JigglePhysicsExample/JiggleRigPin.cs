using System;
using GatorDragonGames.JigglePhysics;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

public class JiggleRigPin : MonoBehaviour, INativeDisposable {
    [SerializeField] private JiggleRig _jiggleRig;
    [SerializeField] private Transform rootPin;
    [SerializeField] private Transform[] pinnedTransforms;
    private Matrix4x4[] rootToPinnedMatrices;
    private EntityId[] pinnedTransformIds;
    private EntityId jiggleRigRootID;
    private NativeArray<Matrix4x4> nativeRootToPinnedMatrices;
    private NativeArray<EntityId> nativePinnedIndices;
    
    void OnEnable() {
        jiggleRigRootID = _jiggleRig.GetJiggleRigData().rootBone.GetEntityId();
        rootToPinnedMatrices = Array.ConvertAll(pinnedTransforms, t => rootPin.worldToLocalMatrix * t.localToWorldMatrix);
        pinnedTransformIds = Array.ConvertAll(pinnedTransforms, t => t.GetEntityId());
        JigglePhysics.JiggleSimulateBegin += OnJiggleSimulateBegin;
        nativeRootToPinnedMatrices = new NativeArray<Matrix4x4>(rootToPinnedMatrices, Allocator.Persistent);
        nativePinnedIndices = new NativeArray<EntityId>(pinnedTransformIds, Allocator.Persistent);
    }

    private void OnDisable() {
        JigglePhysics.JiggleSimulateBegin -= OnJiggleSimulateBegin;
        if (nativeRootToPinnedMatrices.IsCreated) {
            nativeRootToPinnedMatrices.Dispose();
        }

        if (nativePinnedIndices.IsCreated) {
            nativePinnedIndices.Dispose();
        }
    }

    private struct PinTransformJob : IJiggleCustomJob {
        public Matrix4x4 pinnedToWorld;
        public NativeArray<Matrix4x4> pinnedLocalMatrices;
        public NativeArray<EntityId> pinnedEntityIds;
        public NativeArray<JiggleTreeJobData> trees;
        public int pinnedTransformCount;
        public EntityId jiggleRigRootID;
        
        public void Setup(NativeArray<JiggleTreeJobData> trees) {
            this.trees = trees;
        }

        public unsafe void Execute(int index) {
            var tree = trees[index];
            if (tree.rootID != jiggleRigRootID) {
                return;
            }
            for (int i=0; i<pinnedTransformCount; i++) {
                for (int j=0; j<tree.pointCount; j++) {
                    if (!tree.points[j].hasTransform || tree.points[j].transformId != pinnedEntityIds[i]) continue;
                    tree.points[j].verlet.position = (pinnedToWorld * pinnedLocalMatrices[i]).MultiplyPoint3x4(Vector3.zero);
                }
            }
        }

    }

    private void OnJiggleSimulateBegin() {
        var job = new PinTransformJob {
            pinnedToWorld = rootPin.localToWorldMatrix,
            pinnedLocalMatrices = nativeRootToPinnedMatrices,
            pinnedEntityIds = nativePinnedIndices,
            pinnedTransformCount = pinnedTransforms.Length,
            jiggleRigRootID = jiggleRigRootID
        };
        JigglePhysics.ScheduleCustomPostJob(job);
    }

    public void Dispose() {
        nativeRootToPinnedMatrices.Dispose();
        nativePinnedIndices.Dispose();
    }

    public JobHandle Dispose(JobHandle inputDeps) {
        Dispose();
        return inputDeps;
    }
}
