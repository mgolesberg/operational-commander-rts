using UnityEngine;

namespace OCP
{
    // Samples the rendered pose after the scene driver has applied movement and facing.
    public sealed class UnitLocomotionView : MonoBehaviour
    {
        [SerializeField] Transform[] steering;
        [SerializeField] Transform[] wheels;
        [SerializeField] Transform[] legs;
        [SerializeField] Transform[] knees, shoulders, elbows;
        [SerializeField] float radius;
        [SerializeField] float stride;
        GameObject standingPose;
        GameObject kneelingPose;
        bool kneeling;
        float fullHeight, poseHeight;
        Vector3 baseColliderSize;
        Vector3 baseColliderCenter;
        bool colliderCalibrated;
        Vector3 previousPosition;
        float roll;
        float gait;

        internal void SetWheels(Transform[] steering, Transform[] wheels, float radius)
        {
            this.steering = steering;
            this.wheels = wheels;
            this.radius = radius;
        }

        internal void SetInfantryJoints(Transform[] knees, Transform[] shoulders, Transform[] elbows)
        {
            this.knees = knees;
            this.shoulders = shoulders;
            this.elbows = elbows;
        }

        void PoseInfantry(float phase, bool moving)
        {
            if (knees == null || knees.Length != 2) return;
            float lift = moving ? Mathf.Cos(phase) * 44f : 0f;
            knees[0].localRotation = Quaternion.Euler(-Mathf.Max(0f, -lift), 0f, 0f);
            knees[1].localRotation = Quaternion.Euler(-Mathf.Max(0f, lift), 0f, 0f);
            float swing = Mathf.Sin(phase);
            shoulders[0].localRotation = Quaternion.Euler(-22f * swing, 0f, 0f);
            shoulders[1].localRotation = Quaternion.Euler(7f * swing, 0f, 0f);
            elbows[0].localRotation = Quaternion.Euler(-60f - 12f * swing, 0f, 0f);
            // Counter the shoulder swing to keep the laser level during a stride.
            elbows[1].localRotation = Quaternion.Euler(-90f - 7f * swing, 0f, 0f);
        }

        internal void SetLegs(Transform[] legs, float height)
        {
            this.legs = legs;
            stride = height * 0.70f;
            fullHeight = height;
        }

        internal void SetPoses(GameObject standing, GameObject kneelingPoseObject, float height = 0f)
        {
            poseHeight = height;
            standingPose = standing;
            kneelingPose = kneelingPoseObject;
        }

        internal void SetKneeling(bool kneel)
        {
            if (kneel == kneeling)
                return;
            kneeling = kneel;
            if (standingPose != null)
                standingPose.SetActive(!kneel);
            if (kneelingPose != null)
                kneelingPose.SetActive(kneel);
            if (legs != null)
            {
                gait = 0f;
                PoseInfantry(0f, false);
                for (int i = 0; i < legs.Length; i++)
                {
                    if (legs[i] != null)
                        legs[i].localRotation = Quaternion.identity;
                }
            }
            var collider = GetComponentInParent<BoxCollider>();
            if (collider != null)
            {
                if (!colliderCalibrated)
                {
                    baseColliderSize = collider.size;
                    baseColliderCenter = collider.center;
                    colliderCalibrated = true;
                }
                if (kneel && fullHeight > 0f)
                {
                    var kneelHeight = poseHeight > 0f ? poseHeight : fullHeight * 0.5f;
                    collider.size = new Vector3(baseColliderSize.x, kneelHeight, baseColliderSize.z);
                    collider.center = new Vector3(baseColliderCenter.x, kneelHeight / 2f, baseColliderCenter.z);
                }
                else
                {
                    collider.size = baseColliderSize;
                    collider.center = baseColliderCenter;
                }
            }
        }

        void OnEnable() => previousPosition = transform.position;

        void LateUpdate()
        {
            Vector3 position = transform.position;
            var travel = position - previousPosition;
            previousPosition = position;
            travel.y = 0f;
            float distance = travel.magnitude;
            bool moving = distance > 0.0001f && distance <= Mathf.Max(2f, 65f * Time.deltaTime);

            if (wheels != null && wheels.Length > 0)
            {
                if (!moving) return;
                var local = transform.InverseTransformDirection(travel);
                bool reversing = local.z < 0f;
                if (reversing) local = -local;
                float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                roll = Mathf.Repeat(roll + (reversing ? -distance : distance) * Mathf.Rad2Deg / radius, 360f);
                var steer = Quaternion.Euler(0f, yaw, 0f);
                var spin = Quaternion.Euler(roll, 0f, 0f);
                for (int i = 0; i < wheels.Length; i++)
                {
                    steering[i].localRotation = steer;
                    wheels[i].localRotation = spin;
                }
            }
            else if (legs != null && legs.Length == 2)
            {
                if (kneeling)
                    return;
                gait = moving ? Mathf.Repeat(gait + distance / stride, 1f) : 0f;
                float phase = gait * 2f * Mathf.PI;
                PoseInfantry(phase, moving);
                float swing = Mathf.Sin(phase) * 24f;
                legs[0].localRotation = Quaternion.Euler(swing, 0f, 0f);
                legs[1].localRotation = Quaternion.Euler(-swing, 0f, 0f);
            }
        }
    }
}
