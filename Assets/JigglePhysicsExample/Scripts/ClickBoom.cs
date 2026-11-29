using System;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

public class ClickBoom : MonoBehaviour {
    [SerializeField] private InputActionReference clickAction;
    private Collider[] colliders;
    private Camera mainCamera;

    private void OnEnable() {
        clickAction.asset.Enable();
        colliders = new Collider[32];
        mainCamera = Camera.main;
    }

    private void OnDisable() {
        clickAction.asset.Disable();
    }

    private void Update() {
        if (!clickAction.action.IsPressed()) {
            return;
        }
        float radius = 4f;
        
        var ray = mainCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (Physics.Raycast(ray, out var hit)) {
            var explosionCenter = hit.point;
            int hits = Physics.OverlapSphereNonAlloc(explosionCenter, radius, colliders);
            for(int j=0;j<hits;j++) {
                var collider = colliders[j];
                foreach(var jiggleRig in collider.GetComponentsInChildren<GatorDragonGames.JigglePhysics.JiggleRig>()) {
                    var pointCount = jiggleRig.GetPointCount();
                    for (int i = 0; i < pointCount; i++) {
                        var point = jiggleRig.GetPoint(i);
                        var explosionDirection = (Vector3)point.verlet.position - explosionCenter;
                        var distance = explosionDirection.magnitude;
                        if (distance < radius) {
                            var force = (radius - distance) / radius;
                            point.verlet.position += (float3)explosionDirection.normalized * force * 0.25f;
                        }
                        jiggleRig.SetPointVerlet(i, point.verlet);
                    }
                }
            }
        }
    }
}
