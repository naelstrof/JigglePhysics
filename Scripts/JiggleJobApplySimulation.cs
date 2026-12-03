using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace GatorDragonGames.JigglePhysics {

[BurstCompile]
public struct JiggleJobApplySimulation : IJobParallelFor {
    [ReadOnly] [NativeDisableParallelForRestriction] public NativeArray<JiggleTransform> inputPoses;

    [NativeDisableParallelForRestriction] public NativeArray<PoseData> outputPoses; 
    
    [ReadOnly] public NativeArray<JiggleTreeJobData> jiggleTrees;

    public JiggleJobApplySimulation(JiggleMemoryBus bus) {
        inputPoses = bus.simulateInputPoses;
        jiggleTrees = bus.jiggleTreeStructs;
        outputPoses = bus.simulationOutputPoseData;
    }

    public void UpdateArrays(JiggleMemoryBus bus) {
        inputPoses = bus.simulateInputPoses;
        jiggleTrees = bus.jiggleTreeStructs;
        outputPoses = bus.simulationOutputPoseData;
    }
    
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static quaternion FromToRotationFromNormalizedVectors(float3 from, float3 to) {
        var axis = math.normalizesafe(math.cross(from, to), new float3(0f, 0f, 1f));
        var angle = math.acos(math.clamp(math.dot(from, to), -1f, 1f));
        return quaternion.AxisAngle(axis, angle);
    }

    private unsafe void ApplyPose(ref JiggleTreeJobData tree) {
        var rootPoint = tree.points[1];
        var rootSimulationPosition = rootPoint.verlet.position;
        var rootPose = rootPoint.pose;
        var rootParameterElasticity = 1f-(1f-rootPoint.parameters.rootElasticity) * rootPoint.parameters.airDrag;
        
        for (int i = 0; i < tree.pointCount; i++) {
            var point = tree.points+i;
            if (point->childrenCount <= 0) {
                continue;
            }

            var child = tree.points[point->childrenIndices[0]];

            var local_pose = point->pose;
            var local_child_pose = child.pose;
            var local_child_working_position = child.verlet.position;
            var local_working_position = point->verlet.position;

            if (point->parentIndex == -1) {
                continue;
            }

            float3 cachedAnimatedVector = new float3(0f);
            float3 simulatedVector = cachedAnimatedVector;

            if (point->childrenCount <= 1) {
                cachedAnimatedVector = math.normalizesafe(local_child_pose - local_pose, new float3(0,0,1));
                simulatedVector = math.normalizesafe(local_child_working_position - local_working_position, new float3(0,0,1));
            } else {
                var cachedAnimatedVectorSum = new float3(0f);
                var simulatedVectorSum = cachedAnimatedVectorSum;
                for (var j = 0; j < point->childrenCount; j++) {
                    var child_also = tree.points[point->childrenIndices[j]];
                    var local_child_pose_also = child_also.pose;
                    var local_child_working_position_also = child_also.verlet.position;
                    cachedAnimatedVectorSum += math.normalizesafe(local_child_pose_also - local_pose, new float3(0,0,1));
                    simulatedVectorSum +=
                        math.normalizesafe(local_child_working_position_also - local_working_position, new float3(0,0,1));
                }

                cachedAnimatedVector = math.normalizesafe(cachedAnimatedVectorSum * (1f / point->childrenCount), new float3(0,0,1));
                simulatedVector = math.normalizesafe(simulatedVectorSum * (1f / point->childrenCount), new float3(0,0,1));
            }

            var inputPose = tree.GetInputPose(inputPoses, i);
            var transform = new JiggleTransform() {
                isVirtual = !point->hasTransform,
                position = point->verlet.position,
                rotation = math.mul(FromToRotationFromNormalizedVectors(cachedAnimatedVector, simulatedVector), inputPose.rotation),
                blend = point->parameters.blend,
            };
            tree.WriteOutputPose(outputPoses, i, transform, rootSimulationPosition - rootPose, rootSimulationPosition, rootParameterElasticity);
        }
    }

    private bool Validate(JiggleTreeJobData tree) {
        if (!tree.GetIsValid(out string failReason)) {
            throw new InvalidOperationException(failReason);
        }

        return true;
    }

    public void Execute(int index) {
        var tree = jiggleTrees[index];
#if UNITY_EDITOR
        if (!Validate(tree)) {
            return;
        }
#endif
        tree.Sanitize();
        ApplyPose(ref tree);
    }
}

}