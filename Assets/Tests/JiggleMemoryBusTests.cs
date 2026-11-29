using System.Collections.Generic;
using System.Reflection;
using GatorDragonGames.JigglePhysics;
using Unity.Collections;
using Unity.Jobs;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Profiling;

public class JiggleMemoryBusTests {
    private struct ReadTreeArrayJob : IJob {
        [ReadOnly]
        public NativeArray<JiggleTreeJobData> trees;
        public NativeArray<int> result;

        public void Execute() {
            result[0] = trees.Length;
        }
    }
    private static readonly FieldInfo DummyTransformsField = typeof(JiggleMemoryBus).GetField("dummyTransforms", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly MethodInfo InitializeJigglePhysics = typeof(JigglePhysics).GetMethod("Initialize", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly MethodInfo GetJiggleJobsMethod = typeof(JigglePhysics).GetMethod("GetJiggleJobs", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo JigglePhysicsJobsField = typeof(JigglePhysics).GetField("jobs", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleJobsMemoryBusField = typeof(JiggleJobs).GetField("_memoryBus", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleRendererHandleField = typeof(JiggleRenderer).GetField("handleRender", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleRendererHasHandleField = typeof(JiggleRenderer).GetField("hasHandleRender", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleRigDataField = typeof(JiggleRig).GetField("jiggleRigData", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleRigDataCacheLookupField = typeof(JiggleRigData).GetField("transformToCachedDataMap", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleRigSegmentField = typeof(JiggleRig).GetField("segment", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleSegmentPointIndicesField = typeof(JiggleTreeSegment).GetField("pointIndices", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleSegmentRecoveredRigDataField = typeof(JiggleTreeSegment).GetField("recoveredRigData", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleSegmentHasRecoveredCacheField = typeof(JiggleTreeSegment).GetField("hasRecoveredCache", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo JiggleRigLateUpdate = typeof(JiggleRig).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo UpdatePendingParameters = typeof(JigglePhysics).GetMethod("UpdatePendingParameters", BindingFlags.Static | BindingFlags.NonPublic);

    private readonly List<GameObject> gameObjects = new();
    private readonly List<JiggleTree> trees = new();
    private JiggleMemoryBus bus;

    [SetUp]
    public void SetUp() {
        var dummyTransforms = new List<Transform>();
        DummyTransformsField.SetValue(null, dummyTransforms);
        for (int i = 0; i < 4; i++) {
            dummyTransforms.Add(CreateTransform($"test-dummy-{i}"));
        }
        InitializeJigglePhysics.Invoke(null, null);
        bus = new JiggleMemoryBus();
    }

    [TearDown]
    public void TearDown() {
        foreach (var tree in trees) {
            tree.Dispose();
        }
        trees.Clear();

        var jobs = (JiggleJobs)JigglePhysicsJobsField.GetValue(null);
        if (jobs != null) {
            JigglePhysics.Dispose();
        }

        if (bus != null) {
            bus.Dispose();
            bus = null;
        }

        if (DummyTransformsField.GetValue(null) is List<Transform> dummyTransforms) {
            foreach (var transform in dummyTransforms) {
                if (transform != null) {
                    Object.DestroyImmediate(transform.gameObject);
                }
            }
            dummyTransforms.Clear();
        }
        DummyTransformsField.SetValue(null, null);

        for (int i = gameObjects.Count - 1; i >= 0; i--) {
            if (gameObjects[i] != null) {
                Object.DestroyImmediate(gameObjects[i]);
            }
        }
        gameObjects.Clear();
    }


    [Test]
    public void AddThenRemoveBeforeCommitCancelsTreeCommand() {
        var tree = CreateTree(CreateTransform("cancelled-root"));

        bus.ScheduleAdd(tree);
        bus.ScheduleRemove(tree);
        CommitTreesRepeatedly();

        Assert.AreEqual(0, bus.treeCount);
        Assert.AreEqual(0, bus.transformCount);
        Assert.AreEqual(0, bus.GetTransformAccessArray().length);
    }

    [Test]
    public void DisposeReleasesActivePendingCancelledAndDuplicateTrees() {
        var activeTree = CreateTree(CreateTransform("active-root"));
        bus.ScheduleAdd(activeTree);
        CommitTreesRepeatedly();

        var pendingTree = CreateTree(CreateTransform("pending-root"));
        bus.ScheduleAdd(pendingTree);

        var cancelledTree = CreateTree(CreateTransform("cancelled-root"));
        bus.ScheduleAdd(cancelledTree);
        bus.ScheduleRemove(cancelledTree);

        var duplicateTree = CreateTree(CreateTransform("duplicate-root"));
        bus.ScheduleAdd(duplicateTree);
        bus.ScheduleAdd(duplicateTree);

        var disposedBus = bus;
        disposedBus.Dispose();
        Assert.DoesNotThrow(disposedBus.Dispose);
        bus = null;

        AssertTreeDisposed(activeTree);
        AssertTreeDisposed(pendingTree);
        AssertTreeDisposed(cancelledTree);
        AssertTreeDisposed(duplicateTree);
    }

    [Test]
    public void DisposeReleasesReplacedTreesDuringPartialCommit() {
        var root = CreateTransform("replacement-root");
        var oldTree = CreateTree(root, CreateTransform("old-child"));
        var replacement = CreateTree(root, CreateTransform("new-child"));

        bus.ScheduleAdd(oldTree);
        CommitTreesRepeatedly();
        bus.ScheduleRemove(oldTree);
        bus.ScheduleAdd(replacement);
        bus.CommitTrees();

        bus.Dispose();
        bus = null;

        AssertTreeDisposed(oldTree);
        AssertTreeDisposed(replacement);
    }

    [Test]
    public void DisposeCompletesDependencyBeforeReleasingNativeArrays() {
        var result = new NativeArray<int>(1, Allocator.TempJob);
        var handle = new ReadTreeArrayJob {
            trees = bus.jiggleTreeStructs,
            result = result,
        }.Schedule();

        try {
            var disposeHandle = default(JobHandle);
            Assert.DoesNotThrow(() => disposeHandle = bus.Dispose(handle));
            Assert.IsTrue(disposeHandle.IsCompleted);
            Assert.AreEqual(bus.treeCapacity, result[0]);
            bus = null;
        } finally {
            handle.Complete();
            if (bus != null) {
                bus.Dispose();
                bus = null;
            }
            result.Dispose();
        }
    }

    [Test]
    public void PhysicsShutdownCanRepeatAfterRendererInitialization() {
        JigglePhysics.ScheduleRender();
        var jobs = (JiggleJobs)JigglePhysicsJobsField.GetValue(null);
        var memoryBus = (JiggleMemoryBus)JiggleJobsMemoryBusField.GetValue(jobs);
        var result = new NativeArray<int>(1, Allocator.TempJob);
        var handle = new ReadTreeArrayJob {
            trees = memoryBus.jiggleTreeStructs,
            result = result,
        }.Schedule();
        JiggleRendererHandleField.SetValue(null, handle);
        JiggleRendererHasHandleField.SetValue(null, true);

        try {
            Assert.DoesNotThrow(JigglePhysics.Dispose);
            Assert.IsTrue(handle.IsCompleted);
            Assert.AreEqual(memoryBus.treeCapacity, result[0]);
            Assert.IsFalse(memoryBus.jiggleTreeStructs.IsCreated);
            Assert.DoesNotThrow(JigglePhysics.Dispose);
        } finally {
            handle.Complete();
            if (JigglePhysicsJobsField.GetValue(null) != null) {
                JigglePhysics.Dispose();
            }
            result.Dispose();
        }
    }

    [Test]
    public void ReplacementKeepsOneTreeAndReusesItsTransformSlice() {
        var root = CreateTransform("replacement-root");
        var oldChild = CreateTransform("old-child");
        var newChild = CreateTransform("new-child");
        var oldTree = CreateTree(root, oldChild);
        var replacement = CreateTree(root, newChild);

        bus.ScheduleAdd(oldTree);
        CommitTreesRepeatedly();
        bus.ScheduleRemove(oldTree);
        bus.ScheduleAdd(replacement);
        CommitTreesRepeatedly();

        var liveTrees = bus.GetTrees(out var treeCount);
        Assert.AreEqual(1, treeCount);
        Assert.AreEqual(replacement.rootID, liveTrees[0].rootID);
        Assert.AreEqual(0u, liveTrees[0].transformIndexOffset);
        Assert.AreEqual(2, bus.transformCount);
        Assert.AreEqual(newChild, bus.GetTransformAccessArray()[1]);
        AssertTreeDisposed(oldTree);
    }

    [Test]
    public void RemovingTreePreservesSurvivorAndMakesItsFragmentReusable() {
        var firstTree = CreateTree(CreateTransform("first-root"), CreateTransform("first-child"));
        var survivingTree = CreateTree(CreateTransform("surviving-root"), CreateTransform("surviving-child"));
        var replacementTree = CreateTree(CreateTransform("reused-root"), CreateTransform("reused-child"));

        bus.ScheduleAdd(firstTree);
        bus.ScheduleAdd(survivingTree);
        CommitTreesRepeatedly();
        var initialTrees = bus.GetTrees(out _);
        Assert.AreEqual(0u, initialTrees[0].transformIndexOffset);
        Assert.AreEqual(2u, initialTrees[1].transformIndexOffset);

        bus.ScheduleRemove(firstTree);
        CommitTreesRepeatedly();

        var afterRemoval = bus.GetTrees(out var remainingCount);
        Assert.AreEqual(1, remainingCount);
        Assert.AreEqual(survivingTree.rootID, afterRemoval[0].rootID);
        Assert.AreEqual(2u, afterRemoval[0].transformIndexOffset);

        bus.ScheduleAdd(replacementTree);
        CommitTreesRepeatedly();

        var afterReuse = bus.GetTrees(out var finalCount);
        Assert.AreEqual(2, finalCount);
        Assert.AreEqual(survivingTree.rootID, afterReuse[0].rootID);
        Assert.AreEqual(2u, afterReuse[0].transformIndexOffset);
        Assert.AreEqual(replacementTree.rootID, afterReuse[1].rootID);
        Assert.AreEqual(0u, afterReuse[1].transformIndexOffset);
        Assert.AreEqual(4, bus.transformCount);
    }

    [Test]
    public void ResultsSnapshotContainsPublishedTreesAndPoses() {
        var tree = CreateTree(CreateTransform("snapshot-root"));
        bus.ScheduleAdd(tree);
        CommitTreesRepeatedly();

        var expectedPose = new JiggleTransform {
            position = new float3(7f, 8f, 9f),
            rotation = quaternion.identity,
        };
        bus.interpolationOutputPoses[0] = expectedPose;

        bus.GetResults(out var poses, out var treeData, out var poseCount, out var treeCount);

        Assert.AreEqual(1, poseCount);
        Assert.AreEqual(1, treeCount);
        Assert.AreEqual(expectedPose.position, poses[0].position);
        Assert.AreEqual(tree.rootID, treeData[0].rootID);
    }

    [Test]
    public void RotateBuffersSwapsNativePoseInputArrays() {
        var tree = CreateTree(CreateTransform("rotation-root"));
        bus.ScheduleAdd(tree);
        CommitTreesRepeatedly();

        var previousPose = bus.inputPosesPrevious[0];
        var currentPose = new JiggleTransform {
            position = new float3(3f, 4f, 5f),
            rotation = quaternion.identity,
        };
        bus.inputPosesCurrent[0] = currentPose;

        bus.RotateBuffers();

        Assert.AreEqual(currentPose.position, bus.inputPosesPrevious[0].position);
        Assert.AreEqual(previousPose.position, bus.inputPosesCurrent[0].position);
    }

    [Test]
    public void TreeCapacityGrowthPreservesOldDataAndPublishesAcrossTransformBatches() {
        var firstTree = CreateTree(CreateTransform("first-tree"));
        bus.ScheduleAdd(firstTree);
        CommitTreesRepeatedly();
        Assert.AreEqual(512, bus.treeCapacity);

        var expectedPose = new JiggleTransform {
            position = new float3(11f, 12f, 13f),
            rotation = quaternion.identity,
        };
        bus.interpolationOutputPoses[0] = expectedPose;

        var additionalTrees = new List<JiggleTree>();
        for (int i = 0; i < 512; i++) {
            additionalTrees.Add(CreateTree(CreateTransform($"additional-tree-{i}")));
        }
        foreach (var tree in additionalTrees) {
            bus.ScheduleAdd(tree);
        }

        bus.CommitTrees();
        Assert.Greater(bus.treeCapacity, 512);
        Assert.AreEqual(1, bus.treeCount);

        bus.CommitTrees();
        bus.CommitTrees();
        Assert.AreEqual(1, bus.treeCount, "The new tree set must remain unpublished while its transform access array is still being built.");
        CommitTreesRepeatedly();

        Assert.AreEqual(513, bus.treeCount);
        Assert.AreEqual(513, bus.transformCount);
        Assert.AreEqual(513, bus.GetTransformAccessArray().length);
        var snapshotTrees = bus.GetTrees(out var snapshotTreeCount);
        Assert.AreEqual(513, snapshotTreeCount);
        Assert.AreEqual(firstTree.rootID, snapshotTrees[0].rootID);

        bus.GetResults(out var snapshotPoses, out _, out var snapshotPoseCount, out _);
        Assert.AreEqual(513, snapshotPoseCount);
        Assert.AreEqual(expectedPose.position, snapshotPoses[0].position);
    }

    [Test]
    public void SceneColliderCommandsCancelAndRemovedSlotsAreReused() {
        var cancelledCollider = CreateSceneCollider("cancelled-collider", 0.5f);
        bus.ScheduleAdd(cancelledCollider);
        bus.ScheduleRemove(cancelledCollider);
        CommitCollidersRepeatedly();
        Assert.AreEqual(0, bus.sceneColliderCount);

        var firstCollider = CreateSceneCollider("first-collider", 1f);
        bus.ScheduleAdd(firstCollider);
        CommitCollidersRepeatedly();
        Assert.AreEqual(1, bus.sceneColliderCount);
        Assert.IsTrue(bus.GetSceneColliders(out var firstCount)[0].enabled);
        Assert.AreEqual(1, firstCount);

        var replacementCollider = CreateSceneCollider("replacement-collider", 2f);
        bus.ScheduleRemove(firstCollider);
        bus.ScheduleAdd(replacementCollider);
        CommitCollidersRepeatedly();

        var liveColliders = bus.GetSceneColliders(out var colliderCount);
        Assert.AreEqual(1, colliderCount);
        Assert.IsTrue(liveColliders[0].enabled);
        Assert.AreEqual(2f, liveColliders[0].radius);
        Assert.AreEqual(replacementCollider.transform, bus.GetSceneColliderTransformAccessArray()[0]);
    }

    [Test]
    public void PersonalColliderSlicesAreFreedReusedAndDoNotDisturbSurvivors() {
        var firstTree = CreateTreeWithPersonalColliders(1, 0.75f, CreateTransform("first-root"));
        var survivingTree = CreateTreeWithPersonalColliders(1, 1.25f, CreateTransform("surviving-root"));
        var tailTree = CreateTreeWithPersonalColliders(1, 1.5f, CreateTransform("tail-root"));
        var replacementTree = CreateTreeWithPersonalColliders(1, 2.5f, CreateTransform("replacement-root"));

        bus.ScheduleAdd(firstTree);
        bus.ScheduleAdd(survivingTree);
        bus.ScheduleAdd(tailTree);
        CommitTreesRepeatedly();

        var initialTrees = bus.GetTrees(out _);
        Assert.AreEqual(0u, initialTrees[0].colliderIndexOffset);
        Assert.AreEqual(1u, initialTrees[1].colliderIndexOffset);
        Assert.AreEqual(2u, initialTrees[2].colliderIndexOffset);
        Assert.AreEqual(3, bus.personalColliderCount);

        bus.ScheduleRemove(firstTree);
        bus.ScheduleRemove(tailTree);
        bus.ScheduleAdd(replacementTree);
        CommitTreesRepeatedly();

        var liveTrees = bus.GetTrees(out var treeCount);
        Assert.AreEqual(2, treeCount);
        Assert.AreEqual(survivingTree.rootID, liveTrees[0].rootID);
        Assert.AreEqual(1u, liveTrees[0].colliderIndexOffset);
        Assert.AreEqual(replacementTree.rootID, liveTrees[1].rootID);
        Assert.AreEqual(0u, liveTrees[1].colliderIndexOffset);
        Assert.AreEqual(2, bus.personalColliderCount);

        var colliders = bus.GetPersonalColliders(out var colliderCount);
        Assert.AreEqual(2, colliderCount);
        Assert.IsTrue(colliders[0].enabled);
        Assert.IsTrue(colliders[1].enabled);
        Assert.AreEqual(2.5f, colliders[0].radius);
        Assert.AreEqual(1.25f, colliders[1].radius);
    }

    [Test]
    public void PersonalColliderPublicationWaitsForTransformAccessRebuild() {
        for (int treeIndex = 0; treeIndex < 4; treeIndex++) {
            var tree = CreateTree(CreateTransform($"prefix-{treeIndex}"));
            bus.ScheduleAdd(tree);
        }

        var removedTree = CreateTreeWithPersonalColliders(1, CreateTransform("collider-tree"));
        bus.ScheduleAdd(removedTree);

        for (int treeIndex = 0; treeIndex < 4; treeIndex++) {
            var bones = new Transform[128];
            for (int boneIndex = 0; boneIndex < bones.Length; boneIndex++) {
                bones[boneIndex] = CreateTransform($"batch-{treeIndex}-bone-{boneIndex}");
            }
            var tree = CreateTree(bones);
            bus.ScheduleAdd(tree);
        }
        CommitTreesRepeatedly();
        Assert.AreEqual(1, bus.personalColliderCount);
        Assert.IsTrue(bus.GetPersonalColliders(out _)[0].enabled);

        EnsureDummyTransforms(8);
        bus.ScheduleRemove(removedTree);
        bus.CommitTrees();
        bus.CommitTrees();

        Assert.AreEqual(1, bus.personalColliderCount, "The published collider bound must remain stable while transform access arrays are rebuilt.");
        Assert.IsTrue(bus.GetPersonalColliders(out _)[0].enabled, "Published collider data must remain stable until the tree commit completes.");

        CommitTreesRepeatedly();

        Assert.AreEqual(0, bus.personalColliderCount);
        Assert.IsFalse(bus.GetPersonalColliders(out _)[0].enabled);
    }

    [Test]
    public void RepeatedPersonalColliderReplacementDoesNotGrowHighWaterMark() {
        EnsureDummyTransforms(32);
        var root = CreateTransform("reused-root");
        var currentTree = CreateTreeWithPersonalColliders(1, root);
        bus.ScheduleAdd(currentTree);
        CommitTreesRepeatedly();

        for (int i = 0; i < 12; i++) {
            var replacementTree = CreateTreeWithPersonalColliders(1, root);
            bus.ScheduleRemove(currentTree);
            bus.ScheduleAdd(replacementTree);
            CommitTreesRepeatedly();
            currentTree = replacementTree;
        }

        var liveTrees = bus.GetTrees(out var treeCount);
        Assert.AreEqual(1, treeCount);
        Assert.AreEqual(0u, liveTrees[0].colliderIndexOffset);
        Assert.AreEqual(1, bus.personalColliderCount);
    }

    [Test]
    public void PrepareRenderPacksEnabledPersonalColliderChunksWithoutHoles() {
        var colliders = new NativeArray<JiggleCollider>(4, Allocator.Temp);
        var outputPoses = new NativeArray<JiggleTransform>(0, Allocator.Temp);
        var trees = new NativeArray<JiggleTreeJobData>(0, Allocator.Temp);
        var sceneColliders = new NativeArray<JiggleCollider>(0, Allocator.Temp);
        var chunks = new NativeArray<JiggleRenderInstancer.GPUChunk>(4, Allocator.Temp);
        var bounds = new NativeReference<Bounds>(Allocator.Temp);
        var sphereCount = new NativeReference<int>(Allocator.Temp);

        try {
            colliders[0] = CreateRenderSphereCollider(true, 1f);
            colliders[1] = CreateRenderSphereCollider(false, 2f);
            var nonSphereCollider = CreateRenderSphereCollider(true, 4f);
            nonSphereCollider.type = JiggleCollider.JiggleColliderType.Capsule;
            colliders[2] = nonSphereCollider;
            colliders[3] = CreateRenderSphereCollider(true, 3f);
            var job = new JiggleJobPrepareRender {
                personalColliders = colliders,
                sceneColliders = sceneColliders,
                outputPoses = outputPoses,
                trees = trees,
                personalColliderCount = 4,
                sceneColliderCount = 0,
                transformCount = 0,
                treeCount = 0,
                sphereChunks = chunks,
                sphereBounds = bounds,
                sphereCount = sphereCount,
            };

            job.Execute();

            Assert.AreEqual(2, sphereCount.Value);
            Assert.AreEqual(1f, chunks[0].matrix.c3.x);
            Assert.AreEqual(3f, chunks[1].matrix.c3.x);
        } finally {
            colliders.Dispose();
            outputPoses.Dispose();
            trees.Dispose();
            sceneColliders.Dispose();
            chunks.Dispose();
            bounds.Dispose();
            sphereCount.Dispose();
        }
    }

    [Test]
    public void DisposingMemoryBusesReleasesGlobalCellAllocations() {
        const int busCount = 4;
        const int cellCapacity = 2 * 1024 * 1024;
        const long allowedMemoryGrowth = 4 * 1024 * 1024;
        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        var memoryBefore = Profiler.GetTotalAllocatedMemoryLong();

        for (int i = 0; i < busCount; i++) {
            var temporaryBus = new JiggleMemoryBus();
            try {
                var cell = temporaryBus.globalCell.Value;
                cell.Dispose();
                temporaryBus.globalCell.Value = new JiggleGridCell(cellCapacity);
            } finally {
                temporaryBus.Dispose();
            }
        }

        System.GC.Collect();
        System.GC.WaitForPendingFinalizers();
        var memoryAfter = Profiler.GetTotalAllocatedMemoryLong();
        Assert.LessOrEqual(memoryAfter, memoryBefore + allowedMemoryGrowth,
            $"Disposing {busCount} buses should release their global grid-cell buffers; native memory grew by {memoryAfter - memoryBefore} bytes.");
    }

    [Test]
    public void FragmenterReportsExactCapacityAndExtendsInteriorFreeSpaceAtTheNewTail() {
        var exactCapacityFragmenter = new JiggleMemoryFragmenter(4);
        Assert.IsTrue(exactCapacityFragmenter.TryAllocate(4, out var exactCapacityStart));
        Assert.AreEqual(0, exactCapacityStart);
        Assert.AreEqual(3, exactCapacityFragmenter.GetHighestAllocatedIndex());

        var resizedFragmenter = new JiggleMemoryFragmenter(8);
        Assert.IsTrue(resizedFragmenter.TryAllocate(8, out _));
        resizedFragmenter.Free(2, 2);
        resizedFragmenter.Resize(10);

        Assert.IsTrue(resizedFragmenter.TryAllocate(2, out var interiorStart));
        Assert.AreEqual(2, interiorStart);
        Assert.IsTrue(resizedFragmenter.TryAllocate(2, out var newTailStart));
        Assert.AreEqual(8, newTailStart);
        Assert.AreEqual(9, resizedFragmenter.GetHighestAllocatedIndex());
    }

    [Test]
    public void FragmenterResizeAddsNewFreeSpaceAtTheActualCapacityTail() {
        var fragmenter = new JiggleMemoryFragmenter(8);
        Assert.IsTrue(fragmenter.TryAllocate(8, out _));
        fragmenter.Free(2, 2);
        fragmenter.Resize(10);

        Assert.IsTrue(fragmenter.TryAllocate(2, out var interiorStart));
        Assert.AreEqual(2, interiorStart);
        Assert.IsTrue(fragmenter.TryAllocate(2, out var tailStart));
        Assert.AreEqual(8, tailStart);
    }

    [Test]
    public unsafe void ManualAndAnimatedParameterUpdatesReachMergedTreeWithoutResettingMotion() {
        var root = CreateTransform("parameter-root");
        var parentBone = CreateTransform("parameter-parent-bone");
        parentBone.SetParent(root, false);
        parentBone.localPosition = Vector3.up;
        var childRoot = CreateTransform("parameter-child-root");
        childRoot.SetParent(parentBone, false);
        childRoot.localPosition = Vector3.up;
        var childBone = CreateTransform("parameter-child-bone");
        childBone.SetParent(childRoot, false);
        childBone.localPosition = Vector3.up;

        var parentRig = CreateRig(root, true);
        var childRig = CreateRig(childRoot);
        var jobs = (JiggleJobs)GetJiggleJobsMethod.Invoke(null, new object[] { Time.fixedTimeAsDouble, Time.fixedDeltaTime });
        var parentSegment = (JiggleTreeSegment)JiggleRigSegmentField.GetValue(parentRig);
        var tree = parentSegment.jiggleTree;
        trees.Add(tree);

        var rootPointIndex = GetPointIndex(tree, root);
        var rootVirtualPointIndex = GetVirtualPointIndex(tree, root);
        var parentPointIndex = GetPointIndex(tree, parentBone);
        var childRootPointIndex = GetPointIndex(tree, childRoot);
        var childPointIndex = GetPointIndex(tree, childBone);
        var childVirtualPointIndex = GetVirtualPointIndex(tree, childBone);
        var parentPointIndices = (List<int>)JiggleSegmentPointIndicesField.GetValue(parentSegment);
        var childSegment = (JiggleTreeSegment)JiggleRigSegmentField.GetValue(childRig);
        var childPointIndices = (List<int>)JiggleSegmentPointIndicesField.GetValue(childSegment);
        Assert.Contains(parentPointIndex, parentPointIndices);
        Assert.Contains(childPointIndex, childPointIndices);
        Assert.Contains(childVirtualPointIndex, childPointIndices,
            "Virtual tips must be assigned to the segment responsible for their bone.");

        var parentPoint = tree.GetPointVerlet(parentPointIndex);
        parentPoint.position = new float3(12f, 13f, 14f);
        parentPoint.lastPosition = new float3(15f, 16f, 17f);
        tree.SetPointVerletImmediate(parentPointIndex, parentPoint);

        var parentParameters = parentRig.GetInputParameters();
        parentParameters.stiffness = new JiggleTreeCurvedFloat(1f) {
            curveEnabled = true,
            curve = AnimationCurve.Linear(0f, 0f, 1f, 1f),
        };
        parentRig.SetInputParameters(parentParameters);
        parentRig.UpdateParameters();

        var childParameters = childRig.GetInputParameters();
        childParameters.stiffness = new JiggleTreeCurvedFloat(0.25f);
        childRig.SetInputParameters(childParameters);
        childRig.HasAnimatedParameters = true;
        JiggleRigLateUpdate.Invoke(childRig, null);

        jobs.Simulate(Time.fixedTimeAsDouble + Time.fixedDeltaTime, Time.fixedTimeAsDouble + Time.fixedDeltaTime, 1);

        var rootPoint = tree.GetPoint(rootPointIndex);
        Assert.AreEqual(1f, rootPoint.parameters.angleElasticity, "The excluded root must keep its root elasticity override.");
        Assert.AreEqual(1f, rootPoint.parameters.lengthElasticity, "The excluded root must keep its length elasticity override.");
        Assert.AreEqual(1f, rootPoint.parameters.rootElasticity, "The excluded root must keep its root elasticity override.");
        Assert.AreEqual(0f, rootPoint.parameters.elasticitySoften, "The excluded root must keep its soften override.");
        Assert.AreEqual(0f, tree.GetPoint(rootVirtualPointIndex).parameters.angleElasticity, 0.0001f,
            "The virtual point sharing the excluded root bone must keep its curve-derived parameters.");
        Assert.AreEqual(1f / 9f, tree.GetPoint(parentPointIndex).parameters.angleElasticity, 0.0001f,
            "The parent rig's curve should use the point's normalized distance from its own root.");
        Assert.AreEqual(0.0625f, tree.GetPoint(childRootPointIndex).parameters.angleElasticity, 0.0001f,
            "The nested rig root should use the child rig's parameters.");
        Assert.AreEqual(0.0625f, tree.GetPoint(childPointIndex).parameters.angleElasticity, 0.0001f,
            "The nested rig's parameters should continue through its descendants.");
        Assert.AreEqual(new float3(12f, 13f, 14f), tree.GetPoint(parentPointIndex).verlet.position);
        Assert.AreEqual(new float3(15f, 16f, 17f), tree.GetPoint(parentPointIndex).verlet.lastPosition);

        childRig.OnRemove();
        childRig.gameObject.SetActive(false);
        childParameters.stiffness = new JiggleTreeCurvedFloat(0f);
        childRig.SetInputParameters(childParameters);
        childRig.UpdateParameters();
        GetJiggleJobsMethod.Invoke(null, new object[] { Time.fixedTimeAsDouble + Time.fixedDeltaTime, Time.fixedDeltaTime });

        Assert.AreEqual(1f, tree.GetPoint(childPointIndex).parameters.angleElasticity, 0.0001f,
            "A disabled nested rig should no longer override its parent's parameters.");
        Assert.AreEqual(0, childPointIndices.Count, "Removed segments must not retain point indices from the old tree.");
        Assert.Contains(childPointIndex, parentPointIndices,
            "The regenerated parent tree must claim points from the removed nested segment.");
        Assert.Contains(GetVirtualPointIndex(tree, childBone), parentPointIndices,
            "The regenerated parent tree must claim virtual points from the removed nested segment.");
    }

    private Transform CreateTransform(string name) {
        var gameObject = new GameObject(name);
        gameObjects.Add(gameObject);
        return gameObject.transform;
    }

    private void EnsureDummyTransforms(int count) {
        var dummyTransforms = (List<Transform>)DummyTransformsField.GetValue(null);
        while (dummyTransforms.Count < count) {
            dummyTransforms.Add(CreateTransform($"test-dummy-{dummyTransforms.Count}"));
        }
    }

    private JiggleRig CreateRig(Transform rootBone, bool excludeRoot = false) {
        var rigHost = CreateTransform("parameter-rig-host");
        rigHost.gameObject.SetActive(false);
        var rig = rigHost.gameObject.AddComponent<JiggleRig>();
        var rigData = JiggleRigData.Default();
        rigData.rootBone = rootBone;
        rigData.excludeRoot = excludeRoot;
        rigData.OnValidate();
        JiggleRigDataField.SetValue(rig, rigData);
        rigHost.gameObject.SetActive(true);
        if (JiggleRigSegmentField.GetValue(rig) == null) {
            rig.OnInitialize();
        }
        return rig;
    }

    private static unsafe int GetPointIndex(JiggleTree tree, Transform bone) {
        for (int i = 0; i < tree.bones.Length; i++) {
            if (tree.bones[i] == bone && tree.GetPoint(i).hasTransform) {
                return i;
            }
        }
        Assert.Fail($"No simulated point found for bone {bone.name}.");
        return -1;
    }

    private static unsafe int GetVirtualPointIndex(JiggleTree tree, Transform bone) {
        for (int i = 0; i < tree.bones.Length; i++) {
            if (tree.bones[i] == bone && !tree.GetPoint(i).hasTransform) {
                return i;
            }
        }
        Assert.Fail($"No virtual point found for bone {bone.name}.");
        return -1;
    }

    private static unsafe void AssertTreeDisposed(JiggleTree tree) {
        tree.GetStruct(out var treeData);
        Assert.IsTrue(treeData.points == null);
        Assert.AreEqual(0u, treeData.pointCount);
    }

    private JiggleTree CreateTree(params Transform[] bones) {
        return CreateTreeWithPersonalColliders(0, bones);
    }

    private JiggleTree CreateTreeWithPersonalColliders(int personalColliderCount, params Transform[] bones) {
        return CreateTreeWithPersonalColliders(personalColliderCount, 0.5f, bones);
    }

    private JiggleTree CreateTreeWithPersonalColliders(int personalColliderCount, float personalColliderRadius, params Transform[] bones) {
        var points = new List<JigglePoint>(bones.Length);
        for (int i = 0; i < bones.Length; i++) {
            points.Add(new JigglePoint {
                hasTransform = true,
                parentIndex = (short)(i - 1),
                restPosition = bones[i].localPosition,
                restRotation = bones[i].localRotation,
            });
        }

        var personalColliderTransforms = new List<Transform>(personalColliderCount);
        var personalColliders = new List<JiggleCollider>(personalColliderCount);
        for (int i = 0; i < personalColliderCount; i++) {
            personalColliderTransforms.Add(CreateTransform($"personal-collider-{trees.Count}-{i}"));
            personalColliders.Add(new JiggleCollider {
                type = JiggleCollider.JiggleColliderType.Sphere,
                radius = personalColliderRadius,
            });
        }

        var tree = new JiggleTree(new List<Transform>(bones), points, personalColliderTransforms, personalColliders);
        trees.Add(tree);
        return tree;
    }

    private static JiggleCollider CreateRenderSphereCollider(bool enabled, float x) {
        var collider = new JiggleCollider {
            type = JiggleCollider.JiggleColliderType.Sphere,
            enabled = enabled,
            radius = 1f,
            worldRadius = 1f,
            localToWorldMatrix = float4x4.Translate(new float3(x, 0f, 0f)),
        };
        return collider;
    }

    private JiggleColliderSerializable CreateSceneCollider(string name, float radius) {
        return new JiggleColliderSerializable {
            transform = CreateTransform(name),
            collider = new JiggleCollider {
                type = JiggleCollider.JiggleColliderType.Sphere,
                radius = radius,
            },
        };
    }

    private void CommitTreesRepeatedly() {
        for (int i = 0; i < 32; i++) {
            bus.CommitTrees();
        }
    }

    private void CommitCollidersRepeatedly() {
        for (int i = 0; i < 8; i++) {
            bus.CommitColliders();
        }
    }
}