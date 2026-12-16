using UnityEngine;

namespace CharacterStudio
{
    internal sealed class AvatarAlignment
    {
        private readonly Transform sourceHead, targetHead, sourceLeftEye, sourceRightEye, targetLeftEye, targetRightEye;
        private readonly Arm left, right;
        public readonly float Scale;
        public readonly bool UseEyes;
        private readonly Vector3 headRest;
        private readonly Transform neck, sourceHips, targetHips;
        private readonly Vector3 headPosition, neckPosition;
        private readonly float neckLength;
        private readonly float eyeRatio;
        public float HeadFactor { get; private set; } = 1f;
        public float AccessoryLift(bool headset, Vector3 up, bool fitted)
        {
            float pivot = Vector3.Dot(targetHead.position - sourceHead.position, up);
            if (!UseEyes) return Mathf.Clamp(pivot, -.03f, .03f);
            var eyes = (targetLeftEye.position + targetRightEye.position) * .5f;
            float spacing = Vector3.Distance(targetLeftEye.position, targetRightEye.position);
            // Empirical ratios from the manual fit. Use world distances after scaling.
            // Fit already compensates for the eye gap when it positions the head.
            float lift = spacing * (headset ? .27f : .39f);
            if (!fitted)
                lift += Vector3.Dot(eyes - (sourceLeftEye.position + sourceRightEye.position) * .5f, up);
            return Mathf.Clamp(lift, -.04f, .04f);
        }
        public string HandReport => $"wrist distances (cm) L={left.Error:F1} R={right.Error:F1}, finger distances (cm) L={left.FingerError:F1} R={right.FingerError:F1}";

        public AvatarAlignment(Animator source, Animator target)
        {
            sourceHead = source.GetBoneTransform(HumanBodyBones.Head);
            targetHead = target.GetBoneTransform(HumanBodyBones.Head);
            sourceLeftEye = source.GetBoneTransform(HumanBodyBones.LeftEye);
            sourceRightEye = source.GetBoneTransform(HumanBodyBones.RightEye);
            targetLeftEye = target.GetBoneTransform(HumanBodyBones.LeftEye);
            targetRightEye = target.GetBoneTransform(HumanBodyBones.RightEye);
            UseEyes = sourceLeftEye && sourceRightEye && targetLeftEye && targetRightEye;
            headRest = targetHead.localScale;
            sourceHips = source.GetBoneTransform(HumanBodyBones.Hips);
            targetHips = target.GetBoneTransform(HumanBodyBones.Hips);
            neck = target.GetBoneTransform(HumanBodyBones.Neck);
            headPosition = targetHead.localPosition;
            if (neck && targetHead.IsChildOf(neck))
            {
                neckPosition = neck.localPosition;
                neckLength = Vector3.Distance(neck.position, targetHead.position) / target.transform.localScale.y;
            }
            else neck = null;
            if (UseEyes)
            {
                float spacing = Vector3.Distance(targetLeftEye.position, targetRightEye.position);
                if (spacing > .001f)
                    eyeRatio = target.transform.localScale.y * Vector3.Distance(sourceLeftEye.position, sourceRightEye.position) / spacing;
            }
            left = new Arm(source, target, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
            right = new Arm(source, target, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand);

            // Sum bone lengths once so leaning and sitting don't resize the avatar.
            float from = TorsoLength(source), to = TorsoLength(target);
            Scale = from > .001f && to > .001f ? target.transform.localScale.y * from / to : 1f;
        }

        private static float TorsoLength(Animator avatar)
        {
            var hips = avatar.GetBoneTransform(HumanBodyBones.Hips);
            var bone = avatar.GetBoneTransform(HumanBodyBones.Head);
            float length = 0;
            while (bone && bone != hips && bone.parent)
            {
                length += Vector3.Distance(bone.position, bone.parent.position);
                bone = bone.parent;
            }
            return bone == hips ? length : 0;
        }

        public void BeforePose()
        {
            targetHead.localScale = headRest;
            targetHead.localPosition = headPosition;
            if (neck) neck.localPosition = neckPosition;
            left.Restore();
            right.Restore();
        }

        public void Fit(Transform root, CharacterSettings settings)
        {
            // Adjust before anchoring, since resizing moves the eye bones.
            float ratio = eyeRatio > .001f ? eyeRatio : 1f;
            HeadFactor = Mathf.Clamp(ratio / root.localScale.y, .70f, 1f) * .82f * settings.HeadTrim;
            targetHead.localScale = headRest * HeadFactor;
            root.position += sourceHips.position - targetHips.position;
            var correction = sourceHead.position - targetHead.position;
            if (UseEyes)
            {
                var targetAxis = targetRightEye.position - targetLeftEye.position;
                var sourceAxis = sourceRightEye.position - sourceLeftEye.position;
                if (targetAxis.sqrMagnitude > .000001f && sourceAxis.sqrMagnitude > .000001f)
                {
                    var tilt = Quaternion.FromToRotation(targetAxis, sourceAxis);
                    targetHead.rotation = Quaternion.RotateTowards(Quaternion.identity, tilt, 10f) * targetHead.rotation;
                }
                // Balance the headset pivot and glasses when face depth differs.
                var eyeDelta = ((sourceLeftEye.position - targetLeftEye.position) +
                                (sourceRightEye.position - targetRightEye.position)) * .5f;
                correction = eyeDelta + Vector3.ClampMagnitude((correction - eyeDelta) * .5f, .015f);
            }
            // Limit neck deformation for extreme scale trims. Move the root for the remainder.
            var localFit = Vector3.ClampMagnitude(correction, neckLength * root.localScale.y * .35f);
            root.position += correction - localFit + settings.FitOffset;
            var shift = localFit + root.rotation * settings.HeadOffset;
            if (neck) neck.position += shift * .5f;
            targetHead.position += shift * (neck ? .5f : 1f);
            left.Solve(settings.LeftHand, settings.HandFollow);
            right.Solve(settings.RightHand, settings.HandFollow);
        }

        private sealed class Arm
        {
            private readonly Transform upper, elbow, wrist, goal, sourceElbow;
            private readonly Transform sourceFinger, targetFinger;
            public float FingerError => sourceFinger && targetFinger
                ? Vector3.Distance(sourceFinger.position, targetFinger.position) * 100f : float.NaN;
            private Vector3 elbowLocal, wristLocal;
            private bool extended;
            public float Error => wrist && goal ? Vector3.Distance(wrist.position, goal.position) * 100f : float.NaN;

            public Arm(Animator source, Animator target, HumanBodyBones shoulder, HumanBodyBones lower, HumanBodyBones hand)
            {
                upper = target.GetBoneTransform(shoulder);
                elbow = target.GetBoneTransform(lower);
                wrist = target.GetBoneTransform(hand);
                goal = source.GetBoneTransform(hand);
                sourceElbow = source.GetBoneTransform(lower);
                bool isLeft = hand == HumanBodyBones.LeftHand;
                var finger = isLeft ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal;
                sourceFinger = source.GetBoneTransform(finger);
                targetFinger = target.GetBoneTransform(finger);
                if (!sourceFinger || !targetFinger)
                {
                    finger = isLeft ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal;
                    sourceFinger = source.GetBoneTransform(finger);
                    targetFinger = target.GetBoneTransform(finger);
                }
            }

            public void Restore()
            {
                if (!extended) return;
                elbow.localPosition = elbowLocal;
                wrist.localPosition = wristLocal;
                extended = false;
            }

            public void Solve(Vector3 offset, float follow)
            {
                if (!upper || !elbow || !wrist || !goal || !sourceElbow) return;
                var origin = upper.position;
                // Preserve the transferred hand rotation and compensate for different finger reach.
                var destination = goal.position;
                if (sourceFinger && targetFinger)
                {
                    var difference = (sourceFinger.position - goal.position) - (targetFinger.position - wrist.position);
                    destination += Vector3.ClampMagnitude(difference, .04f);
                }
                var delta = Vector3.Lerp(wrist.position, destination, follow) + offset - origin;
                float distance = delta.magnitude;
                float a = Vector3.Distance(origin, elbow.position);
                float b = Vector3.Distance(elbow.position, wrist.position);
                if (distance < .0001f || a < .001f || b < .001f) return;
                var axis = delta / distance;
                var bend = Vector3.ProjectOnPlane(elbow.position - origin, axis);
                if (bend.sqrMagnitude < .000025f)
                    bend = Vector3.ProjectOnPlane(sourceElbow.position - origin, axis);
                if (bend.sqrMagnitude < .000001f)
                    bend = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.right);

                // Allow a small reach correction only when the arm would fully straighten.
                float stretch = Mathf.Clamp(distance / (a + b), 1f, 1.12f);
                if (stretch > 1f)
                {
                    elbowLocal = elbow.localPosition;
                    wristLocal = wrist.localPosition;
                    extended = true;
                    elbow.position = origin + (elbow.position - origin) * stretch;
                    wrist.position = elbow.position + (wrist.position - elbow.position) * stretch;
                    a *= stretch;
                    b *= stretch;
                }
                float reach = Mathf.Clamp(distance, Mathf.Abs(a - b) + .00001f, a + b);
                float along = (a * a - b * b + reach * reach) / (2 * reach);
                float height = Mathf.Sqrt(Mathf.Max(0, a * a - along * along));
                var desiredElbow = axis * along + bend.normalized * height;
                var handRotation = wrist.rotation;
                upper.rotation = Quaternion.FromToRotation(elbow.position - origin, desiredElbow) * upper.rotation;
                elbow.rotation = Quaternion.FromToRotation(wrist.position - elbow.position,
                    origin + axis * reach - elbow.position) * elbow.rotation;
                wrist.rotation = handRotation;
            }
        }
    }
}
