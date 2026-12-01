using System;
using GatorDragonGames.JigglePhysics;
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

    private void OnJiggleSimulateBegin() {
        if (!clickAction.action.IsPressed()) {
            return;
        }

        float radius = 4f;
        
        var ray = mainCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (!Physics.Raycast(ray, out var hit)) return;
        var explosionCenter = hit.point;
        int hits = JigglePhysics.GetOverlappingJigglePointsNoAlloc(new Bounds(explosionCenter, Vector3.one * (radius*2f)), rigData);
        for(int j=0;j<hits;j++) {
            var tree = rigData[j];
            for (int i = 0; i < tree.pointCount; i++) {
                unsafe {
                    var point = tree.points[i];
                    var explosionDirection = (Vector3)point.verlet.position - explosionCenter;
                    var distance = explosionDirection.magnitude;
                    if (distance < radius) {
                        var force = (radius - distance) / radius;
                        point.verlet.position += (float3)explosionDirection.normalized * force * 0.25f;
                    }
                    tree.points[i] = point;
                }
            }
        }
    }
}
