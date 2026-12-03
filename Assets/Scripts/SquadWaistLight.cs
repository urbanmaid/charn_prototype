using UnityEngine;

/// <summary>A hands-free belt light shared by the controlled PA and companions.</summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(800)]
public sealed class SquadWaistLight : MonoBehaviour
{
    private StageTimeOfDay owner;
    private Animator animator;
    private Transform hips, leftArm, rightArm;
    private GameObject mount;
    private Light beam, spill;
    private float nextRigRefresh;

    public void SetOwner(StageTimeOfDay stage) => owner = stage;
    public bool IsOwnedBy(StageTimeOfDay stage) => owner == stage;

    private void Awake()
    {
        mount = new GameObject("PA waist light");
        mount.transform.SetParent(transform, false);
        beam = mount.AddComponent<Light>();
        beam.type = LightType.Spot;
        beam.color = new Color(1f, .9f, .72f);
        beam.intensity = 3.5f;
        beam.range = 16f;
        beam.spotAngle = 85f;
        beam.innerSpotAngle = 48f;
        beam.shadows = LightShadows.Soft;
        beam.shadowResolution = UnityEngine.Rendering.LightShadowResolution.Low;
        beam.shadowBias = .035f;
        beam.shadowNormalBias = .2f;
        var nearby = new GameObject("Belt nearby glow");
        nearby.transform.SetParent(mount.transform, false);
        spill = nearby.AddComponent<Light>();
        spill.type = LightType.Point;
        spill.color = beam.color;
        spill.intensity = .65f;
        spill.range = 3f;
        spill.shadows = LightShadows.None;
        mount.SetActive(false);
    }

    private void LateUpdate()
    {
        bool show = owner && owner.NightLightingActive;
        mount.SetActive(show);
        if (!show) return;

        // Persona exchange may replace the avatar/Animator without replacing this slot.
        if (!animator || Time.unscaledTime >= nextRigRefresh)
        {
            nextRigRefresh = Time.unscaledTime + .75f;
            var basic = GetComponent<BasicBehaviour>();
            animator = basic ? basic.GetAnim : GetComponentInChildren<Animator>();
            hips = leftArm = rightArm = null;
            if (animator && animator.isHuman && animator.avatar && animator.avatar.isValid)
            {
                hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                leftArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                rightArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            }
        }

        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        if (leftArm && rightArm)
        {
            var shoulderRight = Vector3.ProjectOnPlane(rightArm.position - leftArm.position, Vector3.up);
            if (shoulderRight.sqrMagnitude > .001f)
                forward = Vector3.Cross(shoulderRight, Vector3.up).normalized;
        }
        if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward);
        Vector3 waist = hips ? hips.position : transform.position + Vector3.up * .95f;
        // Place the source beyond the torso, on the right side of the belt.
        mount.transform.SetPositionAndRotation(waist + right * .18f + forward * .24f,
            Quaternion.LookRotation((forward + Vector3.down * .38f).normalized, Vector3.up));
    }

    private void OnDisable()
    {
        if (mount) mount.SetActive(false);
    }

    private void OnDestroy()
    {
        if (mount) Destroy(mount);
    }
}
