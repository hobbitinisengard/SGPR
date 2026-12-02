using System;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class FloatingMotion : MonoBehaviour
{
    [Header("Vertical movement (world Y)")]
    [Tooltip("Maximum distance from the initial height, in metres.")]
    [Min(0)] public float heightAmplitude = 0.15f;
    [Tooltip("Seconds per complete up/down cycle.")]
    [Min(0.01f)] public float heightPeriod = 4f;

    [Header("Rocking around world axes")]
    [Tooltip("Maximum rotation around the global X axis, in degrees.")]
    [Min(0)] public float xAngle = 2f;
    [Min(0.01f)] public float xPeriod = 5f;
    [Tooltip("Maximum rotation around the global Z axis, in degrees.")]
    [Min(0)] public float zAngle = 2f;
    [Min(0.01f)] public float zPeriod = 6f;

    [Tooltip("Give each object different phases so they do not move in sync.")]
    public bool randomPhase = true;

    Vector3 initialLocalPosition;
    Quaternion initialLocalRotation;
    Vector3 phases;
    double elapsed;
    bool initialized;

    void OnEnable()
    {
        elapsed = 0;
        phases = randomPhase
            ? new Vector3(UnityEngine.Random.value, UnityEngine.Random.value, UnityEngine.Random.value) * (2 * Mathf.PI)
            : Vector3.zero;
        if (initialized) CapturePose();
    }

    void Start()
    {
        // Instantiated track decorations receive their final pose after OnEnable.
        CapturePose();
        initialized = true;
    }

    void CapturePose()
    {
        initialLocalPosition = transform.localPosition;
        initialLocalRotation = transform.localRotation;
    }

    void LateUpdate()
    {
        // Scaled time keeps the decoration still while the game is paused.
        elapsed += Time.deltaTime;
        Transform parent = transform.parent;
        Vector3 position = parent ? parent.TransformPoint(initialLocalPosition) : initialLocalPosition;
        Quaternion rotation = parent ? parent.rotation * initialLocalRotation : initialLocalRotation;
        position += Vector3.up * Wave(heightAmplitude, heightPeriod, phases.x);
        Quaternion rocking = Quaternion.AngleAxis(Wave(zAngle, zPeriod, phases.z), Vector3.forward) *
            Quaternion.AngleAxis(Wave(xAngle, xPeriod, phases.y), Vector3.right);
        // Premultiplication rotates around world axes, regardless of model orientation.
        transform.SetPositionAndRotation(position, rocking * rotation);
    }

    float Wave(float amplitude, float period, float phase) =>
        amplitude * (float)Math.Sin(elapsed * (2 * Math.PI) / Math.Max(0.01f, period) + phase);

    void OnDisable()
    {
        if (!initialized) return;
        transform.SetLocalPositionAndRotation(initialLocalPosition, initialLocalRotation);
    }
}
