using System.Collections.Generic;
using UnityEngine;

/// <summary>Raises the handheld radar and looks at it during an active scan.</summary>
[DefaultExecutionOrder(600)]
public sealed class KeyRecoveryRadarMotion : MonoBehaviour
{
    private Animator animator;
    private ShootBehaviour shoot;
    private Transform rightUpperArm, rightLowerArm, rightHand;
    private Transform leftUpperArm, leftLowerArm, leftHand;
    private Transform neck, head;
    private GameObject prop;
    private Transform rightGrip, leftSupport, screenFocus;
    private Quaternion rightPalmFrame, leftPalmFrame;
    private Vector3 rightPalmOffset, leftPalmOffset;
    private Transform[] poseBones;
    private Quaternion[] baseRotations, appliedRotations;
    private bool poseApplied;
    private readonly List<FingerJoint> fingerJoints = new();
    private struct FingerJoint
    {
        public Transform Bone, Hand;
        public Vector3 LocalCurlAxis;
        public float Curl;
    }
    private readonly List<Renderer> hiddenWeapons = new();
    private float elapsed, duration;

    public bool IsPlaying { get; private set; }
    public bool IsHolding => IsPlaying && float.IsPositiveInfinity(duration);

    public static bool Hold(GameObject owner) => Play(owner, float.PositiveInfinity);

    public static bool Active(GameObject owner) => owner && owner.TryGetComponent<KeyRecoveryRadarMotion>(out var motion)
        && motion.IsPlaying;

    public static bool Cancel(GameObject owner)
    {
        if (!owner || !owner.TryGetComponent<KeyRecoveryRadarMotion>(out var motion) || !motion.IsPlaying) return false;
        motion.Finish();
        return true;
    }

    public static bool Play(GameObject owner, float duration)
    {
        if (!owner || AmeliaGrenadeThrowMotion.Active(owner)) return false;
        var basic = owner.GetComponent<BasicBehaviour>();
        var anim = basic ? basic.GetAnim : owner.GetComponentInChildren<Animator>();
        if (!anim || !anim.isHuman || !anim.runtimeAnimatorController || KeyRecoveryRadar.HandheldModel == null)
            return false;
        foreach (var bone in new[] { HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm,
            HumanBodyBones.LeftHand, HumanBodyBones.Head })
            if (!anim.GetBoneTransform(bone)) return false;
        var model = KeyRecoveryRadar.HandheldModel;
        if (!model.Find("Right grip pose") || !model.Find("Left support pose") || !model.Find("Screen focus")) return false;

        var component = owner.GetComponent<KeyRecoveryRadarMotion>();
        if (!component) component = owner.AddComponent<KeyRecoveryRadarMotion>();
        if (component.IsPlaying) return component.IsHolding;
        component.Begin(anim, duration);
        return true;
    }

    private void Begin(Animator anim, float holdDuration)
    {
        animator = anim;
        elapsed = 0f;
        duration = Mathf.Max(.5f, holdDuration);
        rightUpperArm = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
        rightLowerArm = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
        rightHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
        leftUpperArm = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
        leftLowerArm = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
        leftHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
        neck = anim.GetBoneTransform(HumanBodyBones.Neck);
        head = anim.GetBoneTransform(HumanBodyBones.Head);
        CalibratePalm(rightHand, HumanBodyBones.RightIndexProximal, HumanBodyBones.RightLittleProximal,
            false, out rightPalmFrame, out rightPalmOffset);
        CalibratePalm(leftHand, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftLittleProximal,
            true, out leftPalmFrame, out leftPalmOffset);
        fingerJoints.Clear();
        AddFingerGrip(false, rightHand, rightPalmFrame);
        AddFingerGrip(true, leftHand, leftPalmFrame);
        var bones = new List<Transform> { rightUpperArm, rightLowerArm, rightHand, leftUpperArm, leftLowerArm, leftHand, neck, head };
        foreach (var joint in fingerJoints) bones.Add(joint.Bone);
        poseBones = bones.ToArray();
        baseRotations = new Quaternion[poseBones.Length];
        appliedRotations = new Quaternion[poseBones.Length];

        shoot = GetComponent<ShootBehaviour>();
        if (shoot)
        {
            shoot.AddShootBlock();
            var weapon = shoot.CurrentWeaponForFeedback;
            if (weapon) foreach (var renderer in weapon.GetComponentsInChildren<Renderer>())
                if (renderer.enabled) { hiddenWeapons.Add(renderer); renderer.enabled = false; }
        }

        CreateHeldRadar();
        IsPlaying = true;
    }

    private void CreateHeldRadar()
    {
        if (!rightHand) return;
        var model = KeyRecoveryRadar.HandheldModel;
        if (!model) return;
        // A stable body-relative prop drives both hands; hand rotation cannot flip its screen away.
        prop = Instantiate(model.gameObject, transform, false);
        prop.name = "Radar held during scan";
        prop.transform.position = rightHand.position;
        prop.transform.localScale = Vector3.one * .62f;
        rightGrip = prop.transform.Find("Right grip pose");
        leftSupport = prop.transform.Find("Left support pose");
        screenFocus = prop.transform.Find("Screen focus");
    }

    private void CalibratePalm(Transform hand, HumanBodyBones indexBone, HumanBodyBones littleBone,
        bool left, out Quaternion frame, out Vector3 offset)
    {
        var index = animator.GetBoneTransform(indexBone);
        var little = animator.GetBoneTransform(littleBone);
        // Finger bones are optional on Humanoid avatars. Keep a wrist-based fallback.
        frame = Quaternion.identity;
        offset = Vector3.zero;
        if (!index || !little) return;
        Vector3 fingers = (index.position + little.position) * .5f - hand.position;
        Vector3 normal = Vector3.Cross(little.position - index.position, fingers) * (left ? -1f : 1f);
        if (fingers.sqrMagnitude < .000001f || normal.sqrMagnitude < .00000001f) return;
        frame = Quaternion.Inverse(hand.rotation) * Quaternion.LookRotation(fingers, normal);
        offset = hand.InverseTransformPoint(hand.position + fingers * .65f);
    }

    private void Update()
    {
        RestorePose();
        if (!IsPlaying) return;
        var health = GetComponent<HealthManager>();
        if (!animator || !animator.isActiveAndEnabled || !prop || (shoot && !shoot.isActiveAndEnabled)
            || (health && health.dead) || AmeliaGrenadeThrowMotion.Active(gameObject))
        {
            Finish();
            return;
        }
        elapsed += Time.deltaTime;
        if (elapsed >= duration) Finish();
    }

    private void LateUpdate()
    {
        if (!IsPlaying || !animator) return;
        float raiseDuration = IsHolding ? .4f : .22f;
        float weight = Mathf.Min(Mathf.SmoothStep(0f, 1f, elapsed / raiseDuration),
            Mathf.Clamp01((duration - elapsed) / .22f));
        if (weight <= 0f) return;

        Transform actor = animator.transform;
        // Humanoid clips can turn the skeleton without turning its GameObject root.
        Vector3 shoulderRight = Vector3.ProjectOnPlane(rightUpperArm.position - leftUpperArm.position, Vector3.up);
        Vector3 forward = Vector3.Cross(shoulderRight, Vector3.up).normalized;
        if (forward.sqrMagnitude < .001f) forward = Vector3.ProjectOnPlane(actor.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
        Vector3 focus = head.position - Vector3.up * .32f + forward * .32f;
        Vector3 screenNormal = (head.position - focus).normalized;
        Quaternion deviceRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(forward, screenNormal), screenNormal);
        Vector3 lowered = actor.position + Vector3.up * .85f + forward * .2f;
        prop.transform.rotation = deviceRotation;
        Vector3 desiredScreen = Vector3.Lerp(lowered, focus, weight);
        prop.transform.position += desiredScreen - screenFocus.position;

        for (int i = 0; i < poseBones.Length; i++)
            if (poseBones[i]) baseRotations[i] = poseBones[i].localRotation;

        Vector3 rightShoulder = rightUpperArm ? rightUpperArm.position : focus + right * .2f;
        Vector3 leftShoulder = leftUpperArm ? leftUpperArm.position : focus - right * .2f;
        Quaternion rightRotation = rightGrip.rotation * Quaternion.Inverse(rightPalmFrame);
        Quaternion leftRotation = leftSupport.rotation * Quaternion.Inverse(leftPalmFrame);
        Vector3 rightTarget = WristTarget(rightHand, rightGrip, rightRotation, rightPalmOffset);
        Vector3 leftTarget = WristTarget(leftHand, leftSupport, leftRotation, leftPalmOffset);
        Quaternion rightStart = rightHand.rotation, leftStart = leftHand.rotation;
        SolveArm(rightUpperArm, rightLowerArm, rightHand, rightTarget,
            rightShoulder + right * .33f - forward * .12f, weight);
        SolveArm(leftUpperArm, leftLowerArm, leftHand, leftTarget,
            leftShoulder - right * .33f - forward * .12f, weight);
        rightHand.rotation = Quaternion.Slerp(rightStart, rightRotation, weight);
        leftHand.rotation = Quaternion.Slerp(leftStart, leftRotation, weight);
        foreach (var joint in fingerJoints)
        {
            Vector3 axis = joint.Hand.TransformDirection(joint.LocalCurlAxis);
            joint.Bone.rotation = Quaternion.AngleAxis(joint.Curl * weight, axis) * joint.Bone.rotation;
        }

        if (screenFocus && head)
        {
            // Rotate the neck first, then solve the head against its final parent transform.
            Quaternion headStart = head.rotation;
            if (neck) AimBone(neck, screenFocus.position, forward, neck.rotation, weight * .28f);
            Vector3 look = screenFocus.position - head.position;
            if (look.sqrMagnitude > .001f)
                AimBone(head, screenFocus.position, forward, headStart, weight * .9f);
        }
        for (int i = 0; i < poseBones.Length; i++)
            if (poseBones[i]) appliedRotations[i] = poseBones[i].localRotation;
        poseApplied = true;
    }

    private static Vector3 WristTarget(Transform hand, Transform grip, Quaternion rotation, Vector3 palmOffset)
    {
        return grip.position - rotation * Vector3.Scale(palmOffset, hand.lossyScale);
    }

    private void AddFingerGrip(bool left, Transform hand, Quaternion palmFrame)
    {
        // Calibrate curl axes from the avatar's palm instead of assuming finger-bone Euler axes.
        Vector3 curlAxis = palmFrame * Vector3.left;
        for (int finger = 0; finger < 4; finger++)
        for (int joint = 0; joint < 3; joint++)
        {
            var first = left ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal;
            var bone = animator.GetBoneTransform((HumanBodyBones)((int)first + finger * 3 + joint));
            if (!bone) continue;
            float curl = left ? (joint == 0 ? 6f : joint == 1 ? 12f : 8f)
                : (joint == 0 ? 18f : joint == 1 ? 65f : 42f);
            fingerJoints.Add(new FingerJoint { Bone = bone, Hand = hand, LocalCurlAxis = curlAxis, Curl = curl });
        }
        // Close the thumb gently against the other side of the handle.
        var thumb = animator.GetBoneTransform(left ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
        if (thumb) fingerJoints.Add(new FingerJoint { Bone = thumb, Hand = hand,
            LocalCurlAxis = palmFrame * Vector3.forward, Curl = left ? -8f : 22f });
    }

    private static void AimBone(Transform bone, Vector3 target, Vector3 actorForward, Quaternion startRotation, float weight)
    {
        Vector3 look = target - bone.position;
        if (look.sqrMagnitude < .0001f) return;
        // Apply a body-forward delta instead of assuming every avatar's bone uses local +Z as its face.
        Quaternion delta = Quaternion.FromToRotation(actorForward, look.normalized);
        bone.rotation = Quaternion.Slerp(startRotation, delta * startRotation, weight);
    }

    private void RestorePose()
    {
        if (!poseApplied || poseBones == null) return;
        for (int i = 0; i < poseBones.Length; i++)
            if (poseBones[i] && Mathf.Abs(Quaternion.Dot(poseBones[i].localRotation, appliedRotations[i])) > .999999f)
                poseBones[i].localRotation = baseRotations[i];
        poseApplied = false;
    }

    private static void SolveArm(Transform upper, Transform lower, Transform hand,
        Vector3 target, Vector3 pole, float weight)
    {
        if (!upper || !lower || !hand) return;
        Vector3 shoulder = upper.position;
        Vector3 currentHand = hand.position;
        target = Vector3.Lerp(currentHand, target, weight);
        float upperLength = Vector3.Distance(shoulder, lower.position);
        float lowerLength = Vector3.Distance(lower.position, currentHand);
        if (upperLength < .01f || lowerLength < .01f) return;

        Vector3 toTarget = target - shoulder;
        float distance = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(upperLength - lowerLength) + .01f,
            upperLength + lowerLength - .01f);
        Vector3 direction = toTarget.normalized;
        Vector3 bend = Vector3.ProjectOnPlane(pole - shoulder, direction).normalized;
        if (bend.sqrMagnitude < .001f) bend = Vector3.Cross(direction, Vector3.up).normalized;
        float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2f * distance);
        float height = Mathf.Sqrt(Mathf.Max(0f, upperLength * upperLength - along * along));
        Vector3 elbowTarget = shoulder + direction * along + bend * height;

        Vector3 upperDirection = lower.position - shoulder;
        Vector3 desiredUpperDirection = elbowTarget - shoulder;
        if (upperDirection.sqrMagnitude > .001f && desiredUpperDirection.sqrMagnitude > .001f)
            upper.rotation = Quaternion.FromToRotation(upperDirection, desiredUpperDirection) * upper.rotation;

        Vector3 lowerDirection = hand.position - lower.position;
        Vector3 desiredLowerDirection = target - lower.position;
        if (lowerDirection.sqrMagnitude > .001f && desiredLowerDirection.sqrMagnitude > .001f)
            lower.rotation = Quaternion.FromToRotation(lowerDirection, desiredLowerDirection) * lower.rotation;
    }

    private void Finish()
    {
        if (!IsPlaying) return;
        IsPlaying = false;
        RestorePose();
        if (prop) { prop.SetActive(false); Destroy(prop); }
        prop = null;
        foreach (var renderer in hiddenWeapons) if (renderer) renderer.enabled = true;
        hiddenWeapons.Clear();
        if (shoot) shoot.RemoveShootBlock();
    }

    private void OnDisable() => Finish();
    private void OnDestroy() => Finish();
}
