using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using GatorDragonGames.JigglePhysics;
using NUnit.Framework;
using Unity.Jobs;
using UnityEngine;

public class JiggleSimulationTests {
    private const float FixedDeltaTime = 0.02f;
    private static readonly FieldInfo RigDataField = typeof(JiggleRig).GetField("jiggleRigData", BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly FieldInfo PhysicsJobsField = typeof(JigglePhysics).GetField("jobs", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly MethodInfo InitializePhysicsMethod = typeof(JigglePhysics).GetMethod("Initialize", BindingFlags.Static | BindingFlags.NonPublic);

    private readonly List<GameObject> gameObjects = new();
    private readonly List<JiggleRig> rigs = new();
    private double simulationTime;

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