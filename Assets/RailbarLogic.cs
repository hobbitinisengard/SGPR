using System.Collections.Generic;
using RVP;
using UnityEngine;

[RequireComponent(typeof(BoxCollider))]
public class RailbarLogic : MonoBehaviour
{
    // Keep serialized fields from existing rails.
    [Min(0)] public float lateralDamping = 18;
    [Min(0)] public float rotationDamping = 24;
    BoxCollider supportTrigger;
    readonly List<Slider> sliders = new();

    sealed class Slider
    {
        public VehicleParent vehicle;
        public Collider[] railColliders;
        public Vector3 localPosition, position;
        public Quaternion rotation, localRotation;
        public float speed;
    }

    void Awake() => supportTrigger = GetComponent<BoxCollider>();
    void OnTriggerStay(Collider other)
    {
        RegisterSupport(other);
        var body = other.attachedRigidbody;
        if (body && body.TryGetComponent(out VehicleParent vehicle) && vehicle.ActiveRailbar == this)
            vehicle.RailbarContactTime = Time.fixedTime;
    }

    void RegisterSupport(Collider other)
    {
        var body = other.attachedRigidbody;
        if (!body || body.isKinematic || !body.TryGetComponent(out VehicleParent vehicle) ||
            !vehicle.Owner || vehicle.ActiveRailbar || CountDownSeq.Countdown > 0 ||
            Time.fixedTime - vehicle.RailbarReleaseTime < 0.2f ||
            vehicle.originalVehiclePhysics == null || vehicle.originalVehiclePhysics.IsLeavingRailbar(this) ||
            !TryGetSupport(vehicle, out var axis, out var normal))
            return;

        var slider = new Slider
        {
            vehicle = vehicle,
            railColliders = CollectRailColliders(),
            localPosition = transform.InverseTransformPoint(body.position),
            position = body.position,
            rotation = body.rotation,
            speed = Vector3.Dot(body.linearVelocity, axis)
        };
        // Preserve the heading, including sideways grinds, while removing landing tilt.
        Vector3 forward = Vector3.ProjectOnPlane(body.rotation * Vector3.forward, normal);
        if (forward.sqrMagnitude > 0.0001f)
            slider.rotation = Quaternion.LookRotation(forward.normalized, normal);
        slider.localRotation = Quaternion.Inverse(transform.rotation) * slider.rotation;
        // Landing alignment is a constraint correction, not angular momentum to carry off the rail.
        body.rotation = slider.rotation;
        vehicle.originalVehiclePhysics.SuspendForRailbar();
        vehicle.ActiveRailbar = this;
        vehicle.RailbarVelocity = axis * slider.speed;
        vehicle.RailbarAngularVelocity = Vector3.zero;
        body.isKinematic = true;
        sliders.Add(slider);
    }

    void FixedUpdate()
    {
        for (int i = sliders.Count - 1; i >= 0; --i)
        {
            var slider = sliders[i];
            var vehicle = slider.vehicle;
            if (!vehicle || vehicle.ActiveRailbar != this)
            {
                sliders.RemoveAt(i);
                continue;
            }
            if (!supportTrigger.enabled || !vehicle.isActiveAndEnabled)
            {
                Release(vehicle);
                continue;
            }
            Vector3 axis = transform.up.normalized;
            Vector3 position = transform.TransformPoint(slider.localPosition) + axis * slider.speed * Time.fixedDeltaTime;
            Quaternion rotation = transform.rotation * slider.localRotation;
            float dt = Time.fixedDeltaTime;
            vehicle.RailbarVelocity = (position - slider.position) / dt;
            Quaternion delta = (rotation * Quaternion.Inverse(slider.rotation)).normalized;
            delta.ToAngleAxis(out float angle, out Vector3 angularAxis);
            if (angle > 180) angle -= 360;
            vehicle.RailbarAngularVelocity = Mathf.Abs(angle) > .00001f && OriginalVehiclePhysics.IsFinite(angularAxis)
                ? angularAxis * (angle * Mathf.Deg2Rad / dt) : Vector3.zero;
            slider.localPosition = transform.InverseTransformPoint(position);
            slider.position = position;
            slider.rotation = rotation;
            vehicle.rb.MovePosition(position);
            vehicle.rb.MoveRotation(rotation);
            float end = supportTrigger.size.y * 0.5f;
            if (Mathf.Abs(slider.localPosition.y - supportTrigger.center.y) >= end)
            {
                Release(vehicle);
            }
        }
    }

    public void Release(VehicleParent vehicle)
    {
        if (!vehicle || vehicle.ActiveRailbar != this) return;
        Vector3 velocity = vehicle.RailbarVelocity;
        Vector3 angularVelocity = vehicle.RailbarAngularVelocity;
        Collider[] railColliders = null;
        // MovePosition/MoveRotation may still be queued for the next PhysX step.
        // Commit both planned poses before returning the body to the source solver.
        if (vehicle.rb)
            foreach (var slider in sliders)
                if (slider.vehicle == vehicle)
                {
                    railColliders = slider.railColliders;
                    vehicle.rb.position = slider.position;
                    vehicle.rb.rotation = slider.rotation;
                    break;
                }
        vehicle.ActiveRailbar = null;
        vehicle.RailbarContactTime = float.NegativeInfinity;
        vehicle.RailbarVelocity = Vector3.zero;
        vehicle.RailbarAngularVelocity = Vector3.zero;
        vehicle.RailbarReleaseTime = Time.fixedTime;
        if (vehicle.rb)
        {
            if (vehicle.originalVehiclePhysics != null)
            {
                vehicle.originalVehiclePhysics.BeginRailbarExit(this, railColliders);
                vehicle.originalVehiclePhysics.ResumeFromRailbar(velocity, angularVelocity);
            }
            else
            {
                vehicle.rb.isKinematic = false;
                vehicle.rb.linearVelocity = velocity;
                vehicle.rb.angularVelocity = angularVelocity;
            }
        }
        for (int i = sliders.Count - 1; i >= 0; --i)
            if (sliders[i].vehicle == vehicle) sliders.RemoveAt(i);
    }

    Collider[] CollectRailColliders()
    {
        // The standard railBar is a non-road Tile with its own solid mesh, so it
        // is not part of a merged road collider. Never ignore an entire track chunk.
        var tile = GetComponentInParent<Tile>();
        if (tile) return tile.GetComponentsInChildren<Collider>(true);
        var colliders = new List<Collider>(GetComponentsInChildren<Collider>(true));
        if (transform.parent) colliders.AddRange(transform.parent.GetComponents<Collider>());
        return colliders.ToArray();
    }

    void OnDisable()
    {
        for (int i = sliders.Count - 1; i >= 0; --i)
        {
            if (sliders[i].vehicle) Release(sliders[i].vehicle);
            else sliders.RemoveAt(i);
        }
    }

    public bool TryGetSupport(VehicleParent vehicle, out Vector3 axis, out Vector3 normal)
    {
        axis = transform.up.normalized;
        Vector3 up = Physics.gravity.sqrMagnitude > 0.0001f ? -Physics.gravity.normalized : Vector3.up;
        normal = Vector3.ProjectOnPlane(up, axis).normalized;
        if (!isActiveAndEnabled || !supportTrigger || !supportTrigger.enabled || !RaceManager.I ||
            normal.sqrMagnitude < 0.5f || Vector3.Dot(vehicle.rb.linearVelocity, normal) > 2f)
            return false;
        // Capture only a landing on the solid rail, not a car passing through its trigger.
        if (!Physics.Raycast(vehicle.rb.position + normal * 2, -normal, out var hit,
            4, RaceManager.I.wheelCastMask, QueryTriggerInteraction.Ignore) ||
            Vector3.Dot(hit.normal, normal) < 0.65f ||
            (supportTrigger.ClosestPoint(hit.point) - hit.point).sqrMagnitude > 0.04f)
            return false;
        normal = hit.normal.normalized;
        return true;
    }
}
