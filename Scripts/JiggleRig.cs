using System;
using UnityEngine;

namespace GatorDragonGames.JigglePhysics {

public class JiggleRig : MonoBehaviour, IJiggleParameterProvider {
    [SerializeField] private JiggleRigData jiggleRigData;
    [SerializeField, Tooltip("Whether to check if parameters have been changed each frame.")] private bool animatedParameters = false;
    
    [NonSerialized] private JiggleTreeSegment segment;
    private bool addedToJiggleTreeSegments = false;

    public JiggleRigData GetJiggleRigData() => jiggleRigData;

    public JiggleTreeInputParameters GetInputParameters() => jiggleRigData.jiggleTreeInputParameters;
    
    
    /// <summary>
    /// Sets the jiggle tree input parameters, but only locally, to send it to jobs either make sure animatedParameters is true, or call UpdateParameters after you're done making changes.
    /// </summary>
    /// <param name="newParameters">The parameters that the jiggles should use to determine their motion.</param>
    public void SetInputParameters(JiggleTreeInputParameters newParameters) {
        jiggleRigData.jiggleTreeInputParameters = newParameters;
    }

    /// <summary>
    /// Updates the simulation with the current input parameters without resetting jiggle motion.
    /// </summary>
    public void UpdateParameters() {
        segment?.UpdateParameters();
    }

    #if !JIGGLEPHYSICS_DISABLE_ON_ENABLE
    private void OnEnable() {
        OnInitialize();
    }
    #endif
    
    #if !JIGGLEPHYSICS_DISABLE_ON_DISABLE
    private void OnDisable() {
        OnRemove();
    }
    #endif

    private void LateUpdate() {
        if (animatedParameters) {
            UpdateParameters();
        }
    }

    /// <summary>
    /// Gives the number of owned points in the jiggle tree. If this is not a root tree, it will return 0 as the points are owned by the root segment.
    /// </summary>
    /// <returns>The number of points owned by this tree</returns>
    public int GetPointCount() {
        return segment?.GetPointCount() ?? 0;
    }
    
    /// <summary>
    /// Gives you a copy of the point at the given index.
    /// </summary>
    /// <param name="index">The index, from 0 to GetPointCount()-1</param>
    /// <returns></returns>
    public JigglePoint GetPoint(int index) {
        return segment.jiggleTree.GetPoint(index);
    }
    
    /// <summary>
    /// Sets the point's verlet simulation at the given index.
    /// </summary>
    /// <param name="index">The index, from 0 to GetPointCount()-1</param>
    /// <param name="verlet">The Verlet point to set.</param>
    public void SetPointVerlet(int index, JigglePointVerlet verlet) {
        segment.jiggleTree.SetPointVerletSafe(index, verlet);
    }

    public void OnInitialize() {
        if (jiggleRigData.rootBone == null) {
            throw new UnityException("Jiggle Rig enabled without a root bone assigned!");
        }

        jiggleRigData.RegenerateCacheLookup();

        segment ??= new JiggleTreeSegment(this);
        segment.SetDirty();
        if (!addedToJiggleTreeSegments) {
            JigglePhysics.AddJiggleTreeSegment(segment);
            addedToJiggleTreeSegments = true;
        }
    }

    public void OnRemove() {
        if (segment != null && addedToJiggleTreeSegments) {
            segment.jiggleTree?.ResetTransformsToRest();
            JigglePhysics.RemoveJiggleTreeSegment(segment);
            addedToJiggleTreeSegments = false;
        }
    }

    /// <summary>
    /// Immediately resamples the rest pose of the bones in the tree. This can be useful if you have modified the bones' transforms on initialization and want to control when the rest pose is sampled.
    /// </summary>
    public void ResampleRestPose() {
        jiggleRigData.ResampleRestPose();
        if (segment != null && segment.jiggleTree != null) {
            segment.jiggleTree.SetDirty();
        }
    }

    public void SnapToRestPose() {
        jiggleRigData.SnapToRestPose();
    }

    public bool HasAnimatedParameters {
        get => animatedParameters;
        set => animatedParameters = value;
    }

    private void OnValidate() {
        if (!jiggleRigData.hasSerializedData) {
            jiggleRigData = JiggleRigData.Default();
        }
        jiggleRigData.OnValidate();
        if (Application.isPlaying) {
            UpdateParameters();
        }
    }

    private void OnDrawGizmosSelected() {
        if (!isActiveAndEnabled) {
            return;
        }

        if (!Application.isPlaying) {
            jiggleRigData.OnDrawGizmosSelected();
        }
    }

}

}
