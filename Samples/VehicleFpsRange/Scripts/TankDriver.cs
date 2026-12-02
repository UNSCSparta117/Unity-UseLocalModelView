using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Drive the interpolated hull on the physics clock, including when braking to a stop.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(BoxCollider))]
public sealed class TankDriver : MonoBehaviour
{
    public float maxSpeed = 11f;
    public float acceleration = 9f;
    public float brake = 16f;
    public float turnSpeed = 55f;

    Rigidbody body;
    PhysicMaterial contactMaterial;

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        // The drive code supplies traction and braking. Static friction from the
        // box collider can otherwise lock the hull in place on flat ground.
        contactMaterial = new PhysicMaterial("Range Tank Contact")
        {
            staticFriction = 0f,
            dynamicFriction = 0f,
            frictionCombine = PhysicMaterialCombine.Minimum
        };
        GetComponent<BoxCollider>().sharedMaterial = contactMaterial;
    }

    void OnDestroy()
    {
        if (contactMaterial != null)
        {
            Destroy(contactMaterial);
        }
    }

    void FixedUpdate()
    {
        Keyboard keyboard = Keyboard.current;
        float throttle = 0f;
        float steer = 0f;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed) throttle += 1f;
            if (keyboard.sKey.isPressed) throttle -= 1f;
            if (keyboard.aKey.isPressed) steer -= 1f;
            if (keyboard.dKey.isPressed) steer += 1f;
            if (keyboard.spaceKey.isPressed) throttle = 0f;
        }

        float step = Time.fixedDeltaTime;
        Vector3 horizontalVelocity = Vector3.ProjectOnPlane(body.velocity, Vector3.up);
        Quaternion rotation = body.rotation;
        if (steer != 0f)
        {
            float turnScale = Mathf.Clamp01(horizontalVelocity.magnitude / 3f + 0.25f);
            rotation *= Quaternion.Euler(0f, steer * turnSpeed * turnScale * step, 0f);
            body.MoveRotation(rotation);
        }

        Vector3 forward = Vector3.ProjectOnPlane(rotation * Vector3.forward, Vector3.up).normalized;
        Vector3 targetVelocity = forward * (throttle * maxSpeed);
        float rate = throttle == 0f ? brake : acceleration;
        Vector3 velocityChange = Vector3.MoveTowards(horizontalVelocity, targetVelocity, rate * step) - horizontalVelocity;
        if (velocityChange.sqrMagnitude > 0.00000001f)
        {
            body.AddForce(velocityChange, ForceMode.VelocityChange);
        }
    }
}
