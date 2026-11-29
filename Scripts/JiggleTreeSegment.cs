using System;
using System.Collections.Generic;
using UnityEngine;

namespace GatorDragonGames.JigglePhysics {

public class JiggleTreeSegment {

    public Transform transform { get; private set; }
    public JiggleTree jiggleTree;
    public JiggleTreeSegment parent { get; private set; }
    private IJiggleParameterProvider jiggleProvider;
    private readonly List<int> pointIndices = new();
    private JiggleTree pointTree;
    private JiggleRigData recoveredRigData;
    private JiggleTransformCachedData[] recoveredCacheSource;
    private bool hasRecoveredCache;
    public JiggleRigData jiggleRigData => jiggleProvider.GetJiggleRigData();
    internal bool ParametersDirty { get; private set; }
    internal JiggleTree ParameterTree => pointTree;
    internal List<int> ParameterPointIndices => pointIndices;

    internal void UpdateParameters() {
        ParametersDirty = true;
    }

    public int GetPointCount() {
        if (parent != null) {
            return 0;
        }
        return jiggleTree?.pointCount ?? 0;
    }

    internal void ClearParameterUpdate() {
        ParametersDirty = false;
    }

    internal void ClearParameterPointIndices() {
        pointIndices.Clear();
        pointTree = null;
    }

    internal void AddParameterPointIndex(JiggleTree tree, int pointIndex) {
        pointTree = tree;
        pointIndices.Add(pointIndex);
    }

    internal JiggleRigData GetParameterRigData(out JiggleTransformCachedData[] providerCache) {
        var rigData = jiggleProvider.GetJiggleRigData();
        providerCache = rigData.transformCachedData;
        if (hasRecoveredCache) {
            if (ReferenceEquals(providerCache, recoveredCacheSource)) {
                rigData.CopyCacheLookupFrom(recoveredRigData);
            } else {
                hasRecoveredCache = false;
                recoveredRigData = default;
                recoveredCacheSource = null;
            }
        }
        return rigData;
    }

    internal JiggleTransformCachedData GetCacheOrRebuild(ref JiggleRigData rigData, JiggleTransformCachedData[] providerCache, Transform bone) {
        try {
            return rigData.GetCache(bone);
        } catch (Exception exception) when (exception is InvalidOperationException || exception is KeyNotFoundException || exception is NullReferenceException) {
            rigData.BuildNormalizedDistanceFromRootList();
            var cache = rigData.GetCache(bone);
            recoveredRigData = rigData;
            recoveredCacheSource = providerCache;
            hasRecoveredCache = true;
            return cache;
        }
    }

    public void SetParent(JiggleTreeSegment jiggleTree) {
        parent?.SetDirty();
        parent = jiggleTree;
        parent?.SetDirty();
        JigglePhysics.SetGlobalDirty();
    }

    public JiggleTreeSegment(IJiggleParameterProvider jiggleProvider) {
        this.jiggleProvider = jiggleProvider;
        var rig = jiggleProvider.GetJiggleRigData();
        transform = rig.rootBone;
        JigglePhysics.SetGlobalDirty();
    }

    private void OnDirty(JiggleTree obj) {
        SetDirty();
    }

    public void RegenerateJiggleTreeIfNeeded() {
        if (jiggleTree == null) {
            JigglePhysics.CreateJiggleTree(jiggleRigData, ref jiggleTree);
            jiggleTree.dirtied += OnDirty;
            return;
        }
        if (jiggleTree.dirty) {
            jiggleTree.dirtied -= OnDirty;
            JigglePhysics.CreateJiggleTree(jiggleRigData, ref jiggleTree);
            jiggleTree.dirtied += OnDirty;
        }
    }

    public void SetDirty() {
        if (jiggleTree is { dirty: false }) {
            JigglePhysics.ScheduleRemoveJiggleTree(jiggleTree);
            jiggleTree.SetDirty();
        }
        parent?.SetDirty();
        JigglePhysics.SetGlobalDirty();
    }

}

}
