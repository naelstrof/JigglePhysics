using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using GatorDragonGames.JigglePhysics;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Debug = UnityEngine.Debug;

public class JiggleSimulationTests {
    private const float FixedDeltaTime = 0.02f;
    private static readonly FieldInfo RigDataField = typeof(JiggleRig).GetField("jiggleRigData", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo PhysicsJobsField = typeof(JigglePhysics).GetField("jobs", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly MethodInfo InitializePhysicsMethod = typeof(JigglePhysics).GetMethod("Initialize", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly MethodInfo GetJiggleJobsMethod = typeof(JigglePhysics).GetMethod("GetJiggleJobs", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleRigSegmentField = typeof(JiggleRig).GetField("segment", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo JiggleSegmentPointIndicesField = typeof(JiggleTreeSegment).GetField("pointIndices", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly MethodInfo JiggleRigLateUpdate = typeof(JiggleRig).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo CustomJobsField = typeof(JiggleJobs).GetField("customJobs", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo CustomJobPoolsField = typeof(JiggleJobs).GetField("customJobPools", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly List<GameObject> gameObjects = new();
    private readonly List<JiggleRig> rigs = new();
    private double simulationTime;

    private struct RecordingCustomJob : IJiggleCustomJob {
        public NativeArray<int> output;
        public int value;

        public void Setup(NativeArray<JiggleTreeJobData> trees) { }

        public void Execute(int index) {
            output[index] = output[index] * 10 + value;
        }
    }

    private struct AlternateRecordingCustomJob : IJiggleCustomJob {
        public NativeArray<int> output;
        public int value;

        public void Setup(NativeArray<JiggleTreeJobData> trees) { }

        public void Execute(int index) {
            output[index] = output[index] * 10 + value;
        }
    }

    [SetUp]
    public void SetUp() {
        JigglePhysics.Dispose();
        InitializePhysicsMethod.Invoke(null, null);
        simulationTime = Time.fixedTimeAsDouble;
    }

    [TearDown]
    public void TearDown() {
        JigglePhysics.Dispose();
        for (int i = gameObjects.Count - 1; i >= 0; i--) {
            if (gameObjects[i] != null) {
                UnityEngine.Object.DestroyImmediate(gameObjects[i]);
            }
        }
        gameObjects.Clear();
        rigs.Clear();
    }

    [TestCase(JiggleCollider.JiggleColliderType.Sphere, true)]
    [TestCase(JiggleCollider.JiggleColliderType.Capsule, true)]
    [TestCase(JiggleCollider.JiggleColliderType.Plane, true)]
    [TestCase(JiggleCollider.JiggleColliderType.Sphere, false)]
    [TestCase(JiggleCollider.JiggleColliderType.Capsule, false)]
    [TestCase(JiggleCollider.JiggleColliderType.Plane, false)]
    public void ColliderTypesMoveTheRigComparedWithAnUncollidedControl(JiggleCollider.JiggleColliderType type, bool personal) {
        const float controlOffset = -5f;
        var colliderTransform = CreateColliderTransform(type, Vector3.zero);
        var collider = CreateCollider(type);
        var personalColliders = personal
            ? new[] { new JiggleColliderSerializable { transform = colliderTransform, collider = collider } }
            : Array.Empty<JiggleColliderSerializable>();

        var collidingRig = CreateRig(Vector3.zero, personalColliders);
        var controlRig = CreateRig(new Vector3(controlOffset, 0f, 0f));

        if (!personal) {
            JigglePhysics.AddJiggleCollider(new JiggleColliderSerializable {
                transform = colliderTransform,
                collider = collider
            });
        }

        AdvanceSteps(12);
        CompleteScheduledJobs();

        var collidingPosition = collidingRig.GetPoint(2).verlet.position;
        var controlPosition = controlRig.GetPoint(2).verlet.position;
        var collidingPoint = new Vector3(collidingPosition.x, collidingPosition.y, collidingPosition.z) - collidingRig.transform.position;
        var controlPoint = new Vector3(controlPosition.x, controlPosition.y, controlPosition.z) - controlRig.transform.position;
        Assert.That(Vector3.Distance(collidingPoint, controlPoint), Is.GreaterThan(0.02f),
            $"Expected the {type} {(personal ? "personal" : "scene")} collider to change the simulated point.");
    }

    [Test]
    public void ShutdownCompletesPendingSimulationAndCanRepeat() {
        var rig = CreateRig(Vector3.zero);
        AdvanceSteps(10);
        Assert.That(rig.GetPointCount(), Is.GreaterThan(0));

        simulationTime += FixedDeltaTime * 1.1f;
        JigglePhysics.ScheduleSimulate(simulationTime, FixedDeltaTime);
        JigglePhysics.SchedulePose(simulationTime);

        Assert.DoesNotThrow(JigglePhysics.Dispose);
        Assert.DoesNotThrow(JigglePhysics.Dispose);
        Assert.DoesNotThrow(() => InitializePhysicsMethod.Invoke(null, null));
        Assert.DoesNotThrow(JigglePhysics.Dispose);
    }

    [Test]
    public void AddingBoneDuringConstructionDoesntCauseException() {
        var rig = CreateRig(Vector3.zero);
        var parent = rig.GetJiggleRigData().rootBone.GetChild(0);
        var gameObject = new GameObject("New Bone");
        gameObject.transform.SetParent(parent);
        AdvanceSteps(5);
    }

    [Test]
    public void ManualAndAnimatedParameterUpdatesReachMergedTreeWithoutResettingMotion() {
        var root = CreateParameterTestTransform("parameter-root");
        var parentBone = CreateParameterTestTransform("parameter-parent-bone");
        parentBone.SetParent(root, false);
        parentBone.localPosition = Vector3.up;
        var childRoot = CreateParameterTestTransform("parameter-child-root");
        childRoot.SetParent(parentBone, false);
        childRoot.localPosition = Vector3.up;
        var childBone = CreateParameterTestTransform("parameter-child-bone");
        childBone.SetParent(childRoot, false);
        childBone.localPosition = Vector3.up;

        var parentRig = CreateParameterTestRig(root, true);
        var childRig = CreateParameterTestRig(childRoot);
        AdvanceSteps(3);
        var parentSegment = (JiggleTreeSegment)JiggleRigSegmentField.GetValue(parentRig);
        var tree = parentSegment.jiggleTree;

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
        tree.SetPointVerletSafe(parentPointIndex, parentPoint);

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
        var childRootAngleElasticityBeforeAnimatedUpdate = tree.GetPoint(childRootPointIndex).parameters.angleElasticity;
        JiggleRigLateUpdate.Invoke(childRig, null);
        Assert.AreEqual(childRootAngleElasticityBeforeAnimatedUpdate, tree.GetPoint(childRootPointIndex).parameters.angleElasticity, 0.0001f,
            "A nested rig with animated parameters disabled should not update its segment in LateUpdate.");
        childRig.HasAnimatedParameters = true;
        JiggleRigLateUpdate.Invoke(childRig, null);

        var capturedRootPoint = default(JigglePoint);
        var capturedRootVirtualPoint = default(JigglePoint);
        var capturedParentPoint = default(JigglePoint);
        var capturedChildRootPoint = default(JigglePoint);
        var capturedChildPoint = default(JigglePoint);
        var capturedParameters = false;
        void CaptureParametersBeforeSimulate() {
            capturedRootPoint = tree.GetPoint(rootPointIndex);
            capturedRootVirtualPoint = tree.GetPoint(rootVirtualPointIndex);
            capturedParentPoint = tree.GetPoint(parentPointIndex);
            capturedChildRootPoint = tree.GetPoint(childRootPointIndex);
            capturedChildPoint = tree.GetPoint(childPointIndex);
            capturedParameters = true;
        }

        JigglePhysics.JiggleSimulateBegin += CaptureParametersBeforeSimulate;
        try {
            AdvanceSteps(1);
        } finally {
            JigglePhysics.JiggleSimulateBegin -= CaptureParametersBeforeSimulate;
        }

        Assert.IsTrue(capturedParameters, "The simulation-begin callback should capture updated parameters.");
        Assert.AreEqual(1f, capturedRootPoint.parameters.angleElasticity, "The excluded root must keep its root elasticity override.");
        Assert.AreEqual(1f, capturedRootPoint.parameters.lengthElasticity, "The excluded root must keep its length elasticity override.");
        Assert.AreEqual(1f, capturedRootPoint.parameters.rootElasticity, "The excluded root must keep its root elasticity override.");
        Assert.AreEqual(0f, capturedRootPoint.parameters.elasticitySoften, "The excluded root must keep its soften override.");
        Assert.AreEqual(0f, capturedRootVirtualPoint.parameters.angleElasticity, 0.0001f,
            "The virtual point sharing the excluded root bone must keep its curve-derived parameters.");
        Assert.AreEqual(1f / 9f, capturedParentPoint.parameters.angleElasticity, 0.0001f,
            "The parent rig's curve should use the point's normalized distance from its own root.");
        Assert.AreEqual(0.0625f, capturedChildRootPoint.parameters.angleElasticity, 0.0001f,
            "The nested rig root should use the child rig's parameters.");
        Assert.AreEqual(0.0625f, capturedChildPoint.parameters.angleElasticity, 0.0001f,
            "The nested rig's parameters should continue through its descendants.");
        Assert.AreEqual(new float3(12f, 13f, 14f), capturedParentPoint.verlet.position);
        Assert.AreEqual(new float3(15f, 16f, 17f), capturedParentPoint.verlet.lastPosition);

        childRig.OnRemove();
        childRig.gameObject.SetActive(false);
        childParameters.stiffness = new JiggleTreeCurvedFloat(0f);
        childRig.SetInputParameters(childParameters);
        childRig.UpdateParameters();
        AdvanceSteps(1);

        Assert.AreEqual(1f, tree.GetPoint(childPointIndex).parameters.angleElasticity, 0.0001f,
            "A disabled nested rig should no longer override its parent's parameters.");
        Assert.AreEqual(0, childPointIndices.Count, "Removed segments must not retain point indices from the old tree.");
        Assert.Contains(childPointIndex, parentPointIndices,
            "The regenerated parent tree must claim points from the removed nested segment.");
        Assert.Contains(GetVirtualPointIndex(tree, childBone), parentPointIndices,
            "The regenerated parent tree must claim virtual points from the removed nested segment.");
    }

    [Test]
    public void EnsureTransformIdsAreCorrect() {
        var root = CreateRig(Vector3.zero);
        var cachedData = root.GetJiggleRigData().transformCachedData;
        AdvanceSteps(3);
#if UNITY_6000_4_OR_NEWER
        var transformIds = new List<EntityId>(Array.ConvertAll(cachedData, x => x.bone.GetEntityId()));
        HashSet<EntityId> traversedIds = new();
#else
        var transformIds = new List<int>(Array.ConvertAll(cachedData, x => x.bone.GetInstanceID()));
        HashSet<int> traversedIds = new();
#endif
        for (int i = 0; i < root.GetPointCount(); i++) {
            var point = root.GetPoint(i);
            if (!point.hasTransform) {
                continue;
            }
            var transformId = point.transformId;
            Assert.Contains(transformId, transformIds, $"Transform ID {transformId} for point {i} is not in the cached transform data.");
            Assert.IsTrue(traversedIds.Add(transformId), $"Transform ID {transformId} for point {i} is duplicated in the cached transform data.");
        }
    }

    [Test]
    public void CustomJobEntriesAreReusedWithUpdatedValuesAndPreserveOrdering() {
        using var output = new NativeArray<int>(1024, Allocator.TempJob);
        CreateRig(Vector3.zero);

        var outputWriter = output;
        void ScheduleCustomJobA() {
            outputWriter[0] = 0;
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 1 });
            JigglePhysics.ScheduleCustomJob(new AlternateRecordingCustomJob { output = output, value = 2 });
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 3 });
        }
        JigglePhysics.JiggleSimulateBegin += ScheduleCustomJobA;
        AdvanceSteps(3);

        JigglePhysics.JiggleSimulateBegin -= ScheduleCustomJobA;

        Assert.That(output[0], Is.EqualTo(123));

        void ScheduleCustomJobB() {
            outputWriter[0] = 0;
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 4 });
            JigglePhysics.ScheduleCustomJob(new AlternateRecordingCustomJob { output = output, value = 5 });
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 6 });
        }
        JigglePhysics.JiggleSimulateBegin += ScheduleCustomJobB;
        AdvanceSteps(1);
        JigglePhysics.JiggleSimulateBegin -= ScheduleCustomJobB;

        Assert.That(output[0], Is.EqualTo(456));
    }

    [Test]
    public void DisposingJobsClearsQueuedEntriesAndPools() {
        using var output = new NativeArray<int>(1024, Allocator.TempJob);
        CreateRig(Vector3.zero);
        void ScheduleCustomJobA() {
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 1 });
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 1 });
        }
        JigglePhysics.JiggleSimulateBegin += ScheduleCustomJobA;
        AdvanceSteps(3);
        JigglePhysics.JiggleSimulateBegin -= ScheduleCustomJobA;
        

        var jobs = (JiggleJobs)PhysicsJobsField.GetValue(null);

        void ScheduleCustomJobB() {
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 2 });
        }
        JigglePhysics.JiggleSimulateBegin += ScheduleCustomJobB;
        AdvanceSteps(1);
        JigglePhysics.JiggleSimulateBegin -= ScheduleCustomJobB;

        JigglePhysics.Dispose();

        Assert.That(((System.Collections.ICollection)CustomJobsField.GetValue(jobs)).Count, Is.EqualTo(0));
        Assert.That(((System.Collections.ICollection)CustomJobPoolsField.GetValue(jobs)).Count, Is.EqualTo(0));
    }

    [Test]
    public void WarmingUpCustomJobEnqueueAvoidsManagedAllocations() {
        const int pooledEntryCount = 16;
        using var output = new NativeArray<int>(1024, Allocator.TempJob);
        CreateRig(Vector3.zero);
        
        void ScheduleCustomJob() {
            JigglePhysics.ScheduleCustomJob(new RecordingCustomJob { output = output, value = 0 });
        }
        JigglePhysics.JiggleSimulateBegin += ScheduleCustomJob;
        AdvanceSteps(3);

        var allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
        AdvanceSteps(pooledEntryCount);
        JigglePhysics.JiggleSimulateBegin -= ScheduleCustomJob;
        var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;

        Assert.That(allocatedBytes, Is.EqualTo(0));
        AdvanceSteps(1);
    }

    [Test]
    public void FixedWorkloadReportsSimulationTimingWithoutHardwareThreshold() {
        const int rigCount = 128;
        const int boneCount = 64;
        const int warmupSteps = 10;
        const int measuredSteps = 100;

        for (int i = 0; i < rigCount; i++) {
            CreateRig(new Vector3(i * 3f, 0f, 0f), boneCount: boneCount);
        }

        AdvanceSteps(warmupSteps);
        var stopwatch = Stopwatch.StartNew();
        AdvanceSteps(measuredSteps);
        stopwatch.Stop();

        var averageMilliseconds = stopwatch.Elapsed.TotalMilliseconds / measuredSteps;
        UnityEngine.Debug.Log($"JigglePhysics PlayMode benchmark: {rigCount} rigs x {boneCount} bones, " +
                              $"{warmupSteps} warm-up + {measuredSteps} measured steps: " +
                              $"{stopwatch.Elapsed.TotalMilliseconds:F2} ms total, {averageMilliseconds:F3} ms/step.");
    }

    private JiggleRig CreateRig(Vector3 position, JiggleColliderSerializable[] personalColliders = null, int boneCount = 3) {
        var rigObject = new GameObject("Jiggle PlayMode Test Rig");
        rigObject.SetActive(false);
        rigObject.transform.position = position;
        gameObjects.Add(rigObject);

        var rootBone = rigObject.transform;
        var current = rootBone;
        for (int i = 1; i < boneCount; i++) {
            var bone = new GameObject($"Bone {i}").transform;
            bone.SetParent(current, false);
            bone.localPosition = Vector3.up;
            current = bone;
        }

        var parameters = JiggleTreeInputParameters.Default();
        parameters.advancedToggle = true;
        parameters.collisionToggle = true;
        parameters.collisionRadius = new JiggleTreeCurvedFloat(0.35f);
        parameters.gravity = new JiggleTreeCurvedFloat(0f);
        parameters.drag = new JiggleTreeCurvedFloat(0f);
        parameters.airDrag = new JiggleTreeCurvedFloat(0f);

        var rigData = JiggleRigData.Default();
        rigData.rootBone = rootBone;
        rigData.jiggleTreeInputParameters = parameters;
        rigData.jiggleColliders = personalColliders ?? Array.Empty<JiggleColliderSerializable>();
        rigData.OnValidate();

        var rig = rigObject.AddComponent<JiggleRig>();
        RigDataField.SetValue(rig, rigData);
        rigObject.SetActive(true);
        rigs.Add(rig);
        return rig;
    }

    private Transform CreateParameterTestTransform(string name) {
        var gameObject = new GameObject(name);
        gameObjects.Add(gameObject);
        return gameObject.transform;
    }

    private JiggleRig CreateParameterTestRig(Transform rootBone, bool excludeRoot = false) {
        var rigHost = CreateParameterTestTransform("parameter-rig-host");
        rigHost.gameObject.SetActive(false);
        var rig = rigHost.gameObject.AddComponent<JiggleRig>();
        var rigData = JiggleRigData.Default();
        rigData.rootBone = rootBone;
        rigData.excludeRoot = excludeRoot;
        rigData.OnValidate();
        RigDataField.SetValue(rig, rigData);
        rigHost.gameObject.SetActive(true);
        rigs.Add(rig);
        return rig;
    }

    private static int GetPointIndex(JiggleTree tree, Transform bone) {
        for (int i = 0; i < tree.bones.Length; i++) {
            if (tree.bones[i] == bone && tree.GetPoint(i).hasTransform) {
                return i;
            }
        }
        Assert.Fail($"No simulated point found for bone {bone.name}.");
        return -1;
    }

    private static int GetVirtualPointIndex(JiggleTree tree, Transform bone) {
        for (int i = 0; i < tree.bones.Length; i++) {
            if (tree.bones[i] == bone && !tree.GetPoint(i).hasTransform) {
                return i;
            }
        }
        Assert.Fail($"No virtual point found for bone {bone.name}.");
        return -1;
    }

    private Transform CreateColliderTransform(JiggleCollider.JiggleColliderType type, Vector3 rigPosition) {
        var colliderObject = new GameObject($"{type} collider");
        colliderObject.transform.position = rigPosition + (type == JiggleCollider.JiggleColliderType.Plane
            ? new Vector3(0.2f, 1.5f, 0f)
            : new Vector3(0f, 1.5f, 0f));
        if (type == JiggleCollider.JiggleColliderType.Plane) {
            colliderObject.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
        }
        gameObjects.Add(colliderObject);
        return colliderObject.transform;
    }

    private static JiggleCollider CreateCollider(JiggleCollider.JiggleColliderType type) {
        return new JiggleCollider {
            type = type,
            radius = 0.5f,
            height = 1f,
            capsuleAxis = JiggleCollider.CapsuleAxis.Y
        };
    }

    private void AdvanceSteps(int count) {
        for (int i = 0; i < count; i++) {
            simulationTime += FixedDeltaTime * 1.1f;
            JigglePhysics.ScheduleSimulate(simulationTime, FixedDeltaTime);
            JigglePhysics.SchedulePose(simulationTime);
            JigglePhysics.CompletePose();
            CompleteScheduledJobs();
        }
    }

    private static void CompleteScheduledJobs() {
        var jobs = (JiggleJobs)PhysicsJobsField.GetValue(null);
        if (jobs != null && jobs.TryGetRenderDependencies(out var handle)) {
            handle.Complete();
        }
    }
}