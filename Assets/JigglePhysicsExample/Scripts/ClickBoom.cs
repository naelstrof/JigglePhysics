using GatorDragonGames.JigglePhysics;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

public class ClickBoom : MonoBehaviour {
    [SerializeField] private InputActionReference clickAction;
    private JiggleTreeJobData[] rigData;
    private Camera mainCamera;

    private void OnEnable() {
        clickAction.asset.Enable();
        rigData = new JiggleTreeJobData[32];
        mainCamera = Camera.main;
        JigglePhysics.JiggleSimulateBegin += OnJiggleSimulateBegin;
    }

    private void OnDisable() {
        clickAction.asset.Disable();
        JigglePhysics.JiggleSimulateBegin -= OnJiggleSimulateBegin;
    }
    
    [BurstCompile]
    private struct ClickBoomJob : IJiggleCustomJob {
        public NativeArray<JiggleTreeJobData> trees;
        
        public float3 explosionCenter;
        public float radius;
        public float force;
        
        public void Setup(NativeArray<JiggleTreeJobData> trees) {
            this.trees = trees;
        }
        public unsafe void Execute(int index) {
            var tree = trees[index];
            for (int i = 0; i < tree.pointCount; i++) {
                var point = tree.points[i];
                var explosionDirection = point.verlet.position - explosionCenter;
                var distance = math.length(explosionDirection);
                if (distance < radius) {
                    var forceAdjust = (radius - distance) / radius;
                    point.verlet.position += (float3)math.normalize(explosionDirection) * force * forceAdjust * 0.25f;
                }
                tree.points[i] = point;
            }
        }
    }

    private void OnJiggleSimulateBegin() {
        if (!clickAction.action.IsPressed()) {
            return;
        }

        float radius = 4f;
        
        var ray = mainCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (!Physics.Raycast(ray, out var hit)) return;
        var explosionCenter = hit.point;
        JigglePhysics.ScheduleCustomPreJob(new ClickBoomJob() {
            explosionCenter = (float3)explosionCenter,
            radius = radius,
            force = 1f
        });
    }
}
