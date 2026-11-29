using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;

namespace GatorDragonGames.JigglePhysics {

public static class JigglePhysics {
    private static Dictionary<Transform, JiggleTreeSegment> jiggleRootLookup;
    private static bool _globalDirty = true;
    private static readonly List<Transform> tempTransforms = new ();
    private static readonly List<JiggleSimulatedPoint> tempPoints = new();
    private static readonly List<JiggleTreeSegment> tempPointOwners = new();
    private static readonly List<JiggleCollider> tempColliders = new ();
    private static readonly List<Transform> tempColliderTransforms = new ();
    private static List<JiggleTreeSegment> rootJiggleTreeSegments;
    private static bool initializedRendering = false;
    private static int skips = 0;

    public const float MERGE_DISTANCE = 0.001f;

    private static JiggleJobs jobs;
    private static bool hasRunThisFrame;
    
    private static double accumulator;
    private static double lastFixedCurrentTime = 0f;

    public static event Action JigglePoseCompleted;

    public static void ScheduleSimulate(double realTime, float fixedDeltaTime) {
        if (hasRunThisFrame) {
            return;
        }

        if (!(realTime - lastFixedCurrentTime > fixedDeltaTime)) return;
        
        while (realTime - lastFixedCurrentTime > fixedDeltaTime) {
            lastFixedCurrentTime += fixedDeltaTime;
            skips = Mathf.Min(skips + 1, 1);
        }
            
        jobs = GetJiggleJobs(lastFixedCurrentTime, fixedDeltaTime);
        jobs.Simulate(lastFixedCurrentTime, realTime, skips);
        skips = 0;
        hasRunThisFrame = true;
    }

    public static void SchedulePose(double currentTime) {
        hasRunThisFrame = false;
        jobs?.SchedulePoses(currentTime);
    }


    public static void CompletePose() {
        jobs?.CompletePoses();
        JigglePoseCompleted?.Invoke();
    }

    public static void OnDrawGizmos() {
        if (!Application.isPlaying) {
            return;
        }

        jobs?.OnDrawGizmos();
    }
    
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Initialize() {
        lastFixedCurrentTime = 0f;
        accumulator = 0;
        rootJiggleTreeSegments = new List<JiggleTreeSegment>();
        jiggleRootLookup = new Dictionary<Transform, JiggleTreeSegment>();
        initializedRendering = false;
        _globalDirty = true;
        jobs?.Dispose();
        jobs = CreateJiggleJobs(Time.fixedTimeAsDouble, Time.fixedDeltaTime);
    }

    public static void Dispose() {
        jobs?.Dispose();
        JiggleRenderer.Dispose();
        rootJiggleTreeSegments = new List<JiggleTreeSegment>();
        jiggleRootLookup = new Dictionary<Transform, JiggleTreeSegment>();
        _globalDirty = true;
        jobs = null;
    }

    public static void ScheduleRender() {
        if (!initializedRendering) {
            JiggleRenderer.OnEnable(jobs);
            initializedRendering = true;
        }
        JiggleRenderer.PrepareRender(jobs);
    }

    public static void CompleteRender(Material proceduralMaterial, Mesh sphere) {
        if (!initializedRendering) {
            JiggleRenderer.OnEnable(jobs);
            initializedRendering = true;
        }

        JiggleRenderer.FinishRender(proceduralMaterial, sphere);
    }
    
    public static void SetGlobalDirty() => _globalDirty = true;

    public static void AddJiggleCollider(JiggleColliderSerializable collider) {
        jobs.ScheduleAdd(collider);
    }

    /// <summary>
    /// Batch-add multiple colliders. Builds a HashSet of existing transforms once,
    /// then adds all new colliders with O(1) dedup instead of O(n) per collider.
    /// </summary>
    public static void AddJiggleColliders(List<JiggleColliderSerializable> colliders) {
        jobs.ScheduleAddBatch(colliders);
    }

    public static void RemoveJiggleCollider(JiggleColliderSerializable collider) {
        jobs?.ScheduleRemove(collider);
    }

    /// <summary>
    /// Batch-remove multiple colliders. Uses a HashSet for O(n+m) dedup
    /// instead of O(n*m) linear scans per collider.
    /// </summary>
    public static void RemoveJiggleColliders(List<JiggleColliderSerializable> colliders) {
        jobs?.ScheduleRemoveBatch(colliders);
    }

    public static void FreeOnComplete(IntPtr pointer) {
        jobs.FreeOnComplete(pointer);
    }
    
    public static void AddJiggleTreeSegment(JiggleTreeSegment jiggleTreeSegment) {
        if (!jiggleRootLookup.TryAdd(jiggleTreeSegment.transform, jiggleTreeSegment)) {
            Debug.LogError("Multiple Jiggle trees detected targeting the same root transform, Jiggle Physics doesn't support this.", jiggleTreeSegment.transform);
            return;
        }
        RemoveAddChildren(jiggleTreeSegment.transform);
        TryAddRootJiggleTreeSegment(jiggleTreeSegment);
        _globalDirty = true;
    }
    
    private static bool GetParentJiggleTreeSegment(Transform t, out JiggleTreeSegment parentJiggleTreeSegment) {
        var current = t;
        while (current.parent != null) {
            current = current.parent;
            if (jiggleRootLookup.TryGetValue(current, out var jiggleTreeSegment)) {
                parentJiggleTreeSegment = jiggleTreeSegment;
                return true;
            }
        }
        parentJiggleTreeSegment = null;
        return false;
    }
    
    private static bool GetJiggleTreeSegmentByBone(Transform t, out JiggleTreeSegment jiggleRoot) {
        if (jiggleRootLookup.TryGetValue(t, out JiggleTreeSegment root)) {
            jiggleRoot = root;
            return true;
        }
        jiggleRoot = null;
        return false;
    }

    private static bool TryAddRootJiggleTreeSegment(JiggleTreeSegment jiggleTreeSegment) {
        var foundParent = GetParentJiggleTreeSegment(jiggleTreeSegment.transform, out var parentJiggleTreeSegment);
        if (foundParent) {
            jiggleTreeSegment.SetParent(parentJiggleTreeSegment);
            parentJiggleTreeSegment.SetDirty();
            return false;
        } else {
            rootJiggleTreeSegments.Add(jiggleTreeSegment);
            return true;
        }
    }

    private static void RemoveAddChildren(Transform t) {
        foreach (Transform child in t) {
            if (jiggleRootLookup.TryGetValue(child, out var jiggleRootSegment)) {
                rootJiggleTreeSegments.Remove(jiggleRootSegment);
                TryAddRootJiggleTreeSegment(jiggleRootSegment);
            }
            RemoveAddChildren(child);
        }
    }
    
    private static JiggleJobs GetJiggleJobs(double fixedTime, float fixedDeltaTime) {
        if (!_globalDirty) {
            return jobs;
        }
        jobs ??= CreateJiggleJobs(fixedTime, fixedDeltaTime);
        jobs.SetFixedDeltaTime(fixedDeltaTime);
        GetJiggleTrees();
        _globalDirty = false;
        return jobs;
    }

    private static JiggleJobs CreateJiggleJobs(double fixedTime, float fixedDeltaTime) {
        var newJobs = new JiggleJobs(fixedTime, fixedDeltaTime);
        newJobs.OnBeforeSimulate += UpdatePendingParameters;
        return newJobs;
    }

    private static void UpdatePendingParameters() {
        if (jiggleRootLookup == null) {
            return;
        }

        foreach (var segment in jiggleRootLookup.Values) {
            if (!segment.ParametersDirty) {
                continue;
            }

            var tree = segment.ParameterTree;
            var pointIndices = segment.ParameterPointIndices;
            if (tree != null && pointIndices.Count > 0) {
                var rigData = segment.GetParameterRigData(out var providerCache);
                for (int i = 0; i < pointIndices.Count; i++) {
                    var pointIndex = pointIndices[i];
                    if (pointIndex < 0 || pointIndex >= tree.points.Length || pointIndex >= tree.bones.Length) {
                        continue;
                    }
                    var bone = tree.bones[pointIndex];
                    if (bone == null) {
                        continue;
                    }

                    var cache = segment.GetCacheOrRebuild(ref rigData, providerCache, bone);
                    var point = tree.points[pointIndex];
                    rigData.GetJiggleBoneParameter(ref point, cache.normalizedDistanceFromRoot);
                    tree.UpdatePointParameters(pointIndex, point);
                }
            }
            segment.ClearParameterUpdate();
        }
    }

    private static void GetJiggleTrees() {
        Profiler.BeginSample("JiggleRoot.GetJiggleTrees");
        // Prune any segments whose root Transform has been destroyed out-of-band
        // (e.g. asset bundle unload, scene teardown, or a rig whose OnDisable was
        // skipped) before attempting to regenerate their trees.
        for (int i = rootJiggleTreeSegments.Count - 1; i >= 0; i--) {
            var seg = rootJiggleTreeSegments[i];
            if (seg.transform == null || seg.jiggleRigData.rootBone == null) {
                if (seg.jiggleTree != null) ScheduleRemoveJiggleTree(seg.jiggleTree);
                seg.ClearParameterPointIndices();
                jiggleRootLookup.Remove(seg.transform);
                rootJiggleTreeSegments.RemoveAt(i);
                continue;
            }
            var currentTree = seg.jiggleTree;
            if (currentTree is { dirty: false }) {
                continue;
            }
            seg.RegenerateJiggleTreeIfNeeded();
            jobs.ScheduleAdd(seg.jiggleTree);
        }
        Profiler.EndSample();
    }

    public static JiggleTree CreateJiggleTree(JiggleRigData jiggleRig, JiggleTree tree) {
        return CreateJiggleTree(jiggleRig, tree, false);
    }

    internal static JiggleTree CreateJiggleTree(JiggleRigData jiggleRig, JiggleTree tree, bool capturePointOwnership) {
        Profiler.BeginSample("JiggleTreeUtility.CreateJiggleTree");
        tempTransforms.Clear();
        tempPoints.Clear();
        tempPointOwners.Clear();
        JiggleTreeSegment rootSegment = null;
        if (capturePointOwnership && GetJiggleTreeSegmentByBone(jiggleRig.rootBone, out var foundRootSegment)) {
            rootSegment = foundRootSegment;
            ClearParameterPointIndicesForTree(rootSegment);
        }
        jiggleRig.GetJiggleColliders(tempColliders);
        jiggleRig.GetJiggleColliderTransforms(tempColliderTransforms);
        if (!jiggleRig.GetCacheIsValid()) jiggleRig.BuildNormalizedDistanceFromRootList();
        var backProjection = Vector3.zero;
        var backProjectionChildCount = jiggleRig.GetValidChildrenCount(jiggleRig.rootBone);
        if (backProjectionChildCount != 0) {
            var pos = jiggleRig.rootBone.position;
            var childPos = jiggleRig.GetValidChild(jiggleRig.rootBone, 0).position;
            var diff = pos - childPos;
            backProjection = pos + diff;
        } else {
            backProjection = jiggleRig.rootBone.position + jiggleRig.rootBone.up * 0.25f;
        }
        jiggleRig.rootBone.GetLocalPositionAndRotation(out var localPosition, out var localRotation);
        var point = new JiggleSimulatedPoint() { // Back projected virtual root
            position = backProjection,
            lastPosition = backProjection,
            parentIndex = -1,
            hasTransform = false,
            animated = false,
            restPosition = localPosition,
            restRotation = localRotation
        };
        jiggleRig.GetJiggleBoneParameter(ref point, 0f);
        tempPoints.Add(point);
        if (capturePointOwnership) tempPointOwners.Add(rootSegment);
        tempTransforms.Add(jiggleRig.rootBone);
        Visit(jiggleRig.rootBone, tempTransforms, tempPoints, 0, jiggleRig, rootSegment, backProjection, 0f, out int childIndex, capturePointOwnership);
        if (childIndex != -1) {
            var rootPoint = tempPoints[0];
            AddChildToPoint(ref rootPoint, childIndex);
            tempPoints[0] = rootPoint;
        }

        Profiler.EndSample();
        JiggleTree result;
        if (tree != null) {
            tree.Set(tempTransforms, tempPoints, tempColliderTransforms, tempColliders);
            result = tree;
        } else {
            result = new JiggleTree(tempTransforms, tempPoints, tempColliderTransforms, tempColliders);
        }
        if (capturePointOwnership) {
            for (int i = 0; i < tempPointOwners.Count; i++) {
                tempPointOwners[i]?.AddParameterPointIndex(result, i);
            }
        }
        return result;
    }

    private static void ClearParameterPointIndicesForTree(JiggleTreeSegment rootSegment) {
        foreach (var segment in jiggleRootLookup.Values) {
            var current = segment;
            while (current != null) {
                if (current == rootSegment) {
                    segment.ClearParameterPointIndices();
                    break;
                }
                current = current.parent;
            }
        }
    }

    public static void VisitForLength(Transform t, JiggleRigData rig, Vector3 lastPosition, float currentLength, out float totalLength) {
        if (t == null || rig.GetIsExcluded(t)) {
            totalLength = Mathf.Max(currentLength, 0.001f);
            return;
        }
        currentLength += Vector3.Distance(lastPosition, t.position);
        totalLength = Mathf.Max(currentLength, 0.001f);
        var validChildrenCount = rig.GetValidChildrenCount(t);
        for (int i = 0; i < validChildrenCount; i++) {
            var child = rig.GetValidChild(t, i);
            VisitForLength(child, rig, t.position, currentLength, out var siblingMaxLength);
            totalLength = Mathf.Max(totalLength, siblingMaxLength);
        }
    }

    private static void Visit(Transform t, List<Transform> transforms, List<JiggleSimulatedPoint> points, int parentIndex, JiggleRigData lastJiggleRig, JiggleTreeSegment lastJiggleTreeSegment, Vector3 lastPosition, float currentLength, out int newIndex, bool capturePointOwnership) {
        if (t == null) {
            newIndex = -1;
            return;
        }
        if (Application.isPlaying && GetJiggleTreeSegmentByBone(t, out JiggleTreeSegment currentJiggleTreeSegment)) {
            lastJiggleRig = currentJiggleTreeSegment.jiggleRigData;
            lastJiggleTreeSegment = currentJiggleTreeSegment;
        }
        if (!lastJiggleRig.GetIsExcluded(t)) {
            var validChildrenCount = lastJiggleRig.GetValidChildrenCount(t);
            var currentPosition = t.position;
            var cache = lastJiggleRig.GetCache(t);
            if (Vector3.Distance(t.position, lastPosition) < MERGE_DISTANCE) {
                if (validChildrenCount > 0) {
                    for (int i = 0; i < validChildrenCount; i++) {
                        var child = lastJiggleRig.GetValidChild(t, i);
                        Visit(child, transforms, points, parentIndex, lastJiggleRig, lastJiggleTreeSegment, lastPosition, currentLength, out int childIndex, capturePointOwnership);
                        if (childIndex != -1) {
                            var record = points[parentIndex];
                            AddChildToPoint(ref record, childIndex);
                            points[parentIndex] = record;
                        }
                    }
                    newIndex = -1;
                } else {
                    transforms.Add(t);
                    var projDir = currentPosition - lastPosition;
                    if (projDir.sqrMagnitude < MERGE_DISTANCE * MERGE_DISTANCE) {
                        var parentPoint = points[parentIndex];
                        if (parentPoint.parentIndex >= 0) {
                            projDir = (Vector3)(parentPoint.position - points[parentPoint.parentIndex].position);
                        }
                        if (projDir.sqrMagnitude < MERGE_DISTANCE * MERGE_DISTANCE) {
                            projDir = t.up * 0.1f;
                        }
                    }
                    var tipPos = currentPosition + projDir;
                    var point = new JiggleSimulatedPoint() { // virtual projected tip
                        position = tipPos,
                        lastPosition = tipPos,
                        distanceFromRoot = currentLength,
                        parentIndex = (short)parentIndex,
                        hasTransform = false,
                        animated = false,
                        restPosition = cache.restLocalPosition,
                        restRotation = new Quaternion(cache.restLocalRotation.x, cache.restLocalRotation.y,
                            cache.restLocalRotation.z, cache.restLocalRotation.w)
                    };
                    lastJiggleRig.GetJiggleBoneParameter(ref point, cache.normalizedDistanceFromRoot);
                    points.Add(point);
                    if (capturePointOwnership) tempPointOwners.Add(lastJiggleTreeSegment);
                    var record = points[parentIndex];
                    AddChildToPoint(ref record, points.Count - 1);
                    points[parentIndex] = record;
                    newIndex = points.Count - 1;
                }
                return;
            }
            transforms.Add(t);

            if (points[parentIndex].hasTransform) {
                currentLength += Vector3.Distance(lastPosition, t.position);
            }
            var otherPoint = new JiggleSimulatedPoint() { // Regular point
                position = currentPosition,
                lastPosition = currentPosition,
                distanceFromRoot = currentLength,
                parentIndex = (short)parentIndex,
                hasTransform = true,
                animated = true,
                restPosition = cache.restLocalPosition,
                restRotation = new Quaternion(cache.restLocalRotation.x, cache.restLocalRotation.y, cache.restLocalRotation.z, cache.restLocalRotation.w)
            };
            lastJiggleRig.GetJiggleBoneParameter(ref otherPoint, cache.normalizedDistanceFromRoot);
            if ((lastJiggleRig.excludeRoot && t == lastJiggleRig.rootBone) || lastJiggleRig.GetIsExcluded(t)) {
                otherPoint.angleElasticity = 1f;
                otherPoint.lengthElasticity = 1f;
                otherPoint.rootElasticity = 1f;
                otherPoint.elasticitySoften = 0f;
            }
            points.Add(otherPoint);
            if (capturePointOwnership) tempPointOwners.Add(lastJiggleTreeSegment);
            newIndex = points.Count - 1;
            
            if (validChildrenCount == 0) {
                transforms.Add(t);
                var point = new JiggleSimulatedPoint() { // virtual projected tip
                    position = currentPosition + (currentPosition - lastPosition),
                    lastPosition = currentPosition + (currentPosition - lastPosition),
                    distanceFromRoot = currentLength,
                    parentIndex = (short)newIndex,
                    hasTransform = false,
                    animated = false,
                    restPosition = cache.restLocalPosition,
                    restRotation = new Quaternion(cache.restLocalRotation.x, cache.restLocalRotation.y,
                        cache.restLocalRotation.z, cache.restLocalRotation.w)
                };
                lastJiggleRig.GetJiggleBoneParameter(ref point, cache.normalizedDistanceFromRoot);
                points.Add(point);
                if (capturePointOwnership) tempPointOwners.Add(lastJiggleTreeSegment);
                var record = points[newIndex];
                AddChildToPoint(ref record, points.Count - 1);
                points[newIndex] = record;
            } else {
                for (int i = 0; i < validChildrenCount; i++) {
                    var child = lastJiggleRig.GetValidChild(t, i);
                    Visit(child, transforms, points, newIndex, lastJiggleRig, lastJiggleTreeSegment, currentPosition, currentLength, out int childIndex, capturePointOwnership);
                    if (childIndex != -1) {
                        var record = points[newIndex];
                        AddChildToPoint(ref record, childIndex);
                        points[newIndex] = record;
                    }
                }
            }
        } else {
            newIndex = -1;
        }

    }

    private static void AddChildToPoint(ref JiggleSimulatedPoint point, int childIndex) {
        if (point.childrenCount>=JiggleSimulatedPoint.MAX_CHILDREN) {
            Debug.LogWarning($"JigglePhysics: Bone exceeded maximum of {JiggleSimulatedPoint.MAX_CHILDREN} children, extra children will be ignored.");
            return;
        }
        point.childrenIndices.Add((short)childIndex);
    }
    
    public static void ScheduleRemoveJiggleTree(JiggleTree jiggleTree) {
        jobs?.ScheduleRemove(jiggleTree);
    }
    
    public static void RemoveJiggleTreeSegment(JiggleTreeSegment jiggleTreeSegment) {
        jiggleTreeSegment.ClearParameterPointIndices();
        if (rootJiggleTreeSegments.Contains(jiggleTreeSegment)) {
            rootJiggleTreeSegments.Remove(jiggleTreeSegment);
        }

        jiggleRootLookup.Remove(jiggleTreeSegment.transform);

        // Re-parent orphaned children to the removed segment's parent
        foreach (var kvp in jiggleRootLookup) {
            if (kvp.Value.parent != jiggleTreeSegment) continue;
            kvp.Value.SetParent(jiggleTreeSegment.parent);
            if (kvp.Value.parent == null && !rootJiggleTreeSegments.Contains(kvp.Value)) {
                rootJiggleTreeSegments.Add(kvp.Value);
            }
        }

        jiggleTreeSegment.SetDirty();

        if (jiggleTreeSegment.parent != null) {
            jiggleTreeSegment.parent.SetDirty();
            jiggleTreeSegment.SetParent(null);
        }

        SetGlobalDirty();
    }

}

}