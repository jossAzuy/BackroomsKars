using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Controlador arcade de go kart basado en una esfera física (estilo Mario Kart).
/// La esfera (Rigidbody) se mueve con fuerzas; el kart visual la sigue,
/// gira con la dirección y se alinea con el suelo. Incluye derrape con turbo.
///
/// Jerarquía esperada:
///   KartSphere  (Rigidbody + SphereCollider)   <- objeto raíz SEPARADO
///   Kart        (este script)
///     └─ KartModel (tu modelo 3D)
///          ├─ ruedas...
/// </summary>
public class KartController : MonoBehaviour
{
    [Header("Referencias")]
    [Tooltip("Rigidbody de la esfera que mueve al kart")]
    public Rigidbody sphere;
    [Tooltip("Modelo visual del kart (hijo de este objeto)")]
    public Transform kartModel;
    [Tooltip("Ruedas delanteras (giran con la dirección)")]
    public Transform[] frontWheels;
    [Tooltip("Todas las ruedas (giran según la velocidad)")]
    public Transform[] allWheels;

    [Header("Motor")]
    public float acceleration = 30f;          // fuerza hacia adelante
    public float reverseAcceleration = 12f;   // fuerza en reversa
    public float accelSmoothing = 6f;         // qué tan rápido responde el acelerador
    public float extraGravity = 25f;          // gravedad extra para que no "flote"

    [Header("Dirección")]
    public float steering = 90f;              // grados por segundo
    public float speedForFullSteer = 6f;      // a esta velocidad ya gira al 100%
    [Range(0f, 20f)] public float grip = 8f;  // agarre lateral normal
    [Range(0f, 20f)] public float driftGrip = 2f; // agarre lateral derrapando

    [Header("Derrape y turbo")]
    public float driftMinSpeed = 8f;
    public float driftModelAngle = 25f;       // inclinación visual al derrapar
    public float[] boostTiers = { 1f, 2f, 3f };       // segundos de carga por nivel
    public float[] boostDurations = { 0.4f, 0.8f, 1.3f };
    public float boostAcceleration = 25f;

    [Header("Suelo")]
    public LayerMask groundLayers = ~0;
    public float groundCheckDistance = 1.2f;
    public float alignSpeed = 8f;
    public Vector3 modelOffset = new Vector3(0f, -0.45f, 0f);

    [Header("Visual")]
    public float maxWheelSteerAngle = 30f;
    public float wheelRadius = 0.3f;
    [Tooltip("Actívalo si las ruedas giran al revés")]
    public bool invertWheelSpin = false;

    // Estado
    float throttleInput, steerInput;
    bool driftHeld, driftPressed;
    float currentAccel;
    bool grounded;
    bool drifting;
    int driftDirection;
    float driftCharge;
    float boostTimer;
    float currentWheelSteer;
    float wheelSpinAngle;

    // Rotaciones originales (los modelos de Blender suelen venir con X = -90)
    Quaternion baseModelRotation = Quaternion.identity;
    Quaternion[] baseWheelRotations;

    public bool IsDrifting => drifting;
    public bool IsBoosting => boostTimer > 0f;
    public float ForwardSpeed => Vector3.Dot(GetVelocity(), transform.forward);

    void Start()
    {
        if (kartModel != null)
            baseModelRotation = kartModel.localRotation;

        if (allWheels != null)
        {
            baseWheelRotations = new Quaternion[allWheels.Length];
            for (int i = 0; i < allWheels.Length; i++)
                if (allWheels[i] != null) baseWheelRotations[i] = allWheels[i].localRotation;
        }

        if (sphere != null)
        {
            sphere.interpolation = RigidbodyInterpolation.Interpolate;
            sphere.collisionDetectionMode = CollisionDetectionMode.Continuous;
        }
    }

    void Update()
    {
        ReadInput();

        float forwardSpeed = ForwardSpeed;

        // --- Aceleración ---
        float target = throttleInput >= 0f
            ? throttleInput * acceleration
            : throttleInput * reverseAcceleration;
        if (boostTimer > 0f)
        {
            target += boostAcceleration;
            boostTimer -= Time.deltaTime;
        }
        currentAccel = Mathf.Lerp(currentAccel, target, accelSmoothing * Time.deltaTime);

        // --- Inicio de derrape ---
        if (driftPressed && grounded && !drifting &&
            Mathf.Abs(steerInput) > 0.2f && forwardSpeed > driftMinSpeed)
        {
            drifting = true;
            driftDirection = steerInput > 0f ? 1 : -1;
            driftCharge = 0f;
        }

        // --- Dirección ---
        float steerAmount;
        if (drifting)
        {
            // Siempre gira hacia el lado del derrape; el jugador solo abre o cierra la curva (0.4x a 1.6x)
            steerAmount = driftDirection * (1f + 0.6f * steerInput * driftDirection);
            driftCharge += Time.deltaTime * (0.6f + 0.4f * Mathf.Abs(steerInput));

            if (!driftHeld || forwardSpeed < driftMinSpeed * 0.5f)
                EndDrift();
        }
        else
        {
            steerAmount = steerInput;
        }

        // No gira estando quieto; en reversa la dirección se invierte
        float speedFactor = Mathf.Clamp01(Mathf.Abs(forwardSpeed) / speedForFullSteer);
        float reverseSign = forwardSpeed < -0.5f ? -1f : 1f;
        float yaw = steerAmount * steering * speedFactor * reverseSign * Time.deltaTime;
        transform.Rotate(0f, yaw, 0f, Space.Self);

        // --- Seguir a la esfera y alinearse al suelo ---
        transform.position = sphere.position + transform.rotation * modelOffset;
        AlignToGround();

        UpdateVisuals(forwardSpeed);
    }

    void FixedUpdate()
    {
        Vector3 origin = sphere.position; // el rayo nace dentro de la esfera, así que no la detecta
        grounded = Physics.Raycast(origin, Vector3.down, groundCheckDistance,
                                   groundLayers, QueryTriggerInteraction.Ignore);

        if (grounded)
        {
            // Empuje en la dirección a la que mira el kart
            sphere.AddForce(transform.forward * currentAccel, ForceMode.Acceleration);

            // Agarre lateral: elimina el deslizamiento hacia los lados
            Vector3 vel = GetVelocity();
            Vector3 lateral = Vector3.Project(vel, transform.right);
            float g = drifting ? driftGrip : grip;
            sphere.AddForce(-lateral * g, ForceMode.Acceleration);
        }

        sphere.AddForce(Vector3.down * extraGravity, ForceMode.Acceleration);
    }

    void EndDrift()
    {
        drifting = false;
        for (int i = boostTiers.Length - 1; i >= 0; i--)
        {
            if (driftCharge >= boostTiers[i])
            {
                boostTimer = boostDurations[Mathf.Min(i, boostDurations.Length - 1)];
                break;
            }
        }
        driftCharge = 0f;
    }

    /// <summary>Nivel de turbo cargado (0 = nada). Útil para chispas de colores.</summary>
    public int CurrentBoostTier()
    {
        if (!drifting) return 0;
        int tier = 0;
        for (int i = 0; i < boostTiers.Length; i++)
            if (driftCharge >= boostTiers[i]) tier = i + 1;
        return tier;
    }

    void AlignToGround()
    {
        if (Physics.Raycast(sphere.position, Vector3.down, out RaycastHit hit,
                            groundCheckDistance + 0.5f, groundLayers, QueryTriggerInteraction.Ignore))
        {
            Quaternion target = Quaternion.FromToRotation(transform.up, hit.normal) * transform.rotation;
            transform.rotation = Quaternion.Slerp(transform.rotation, target, alignSpeed * Time.deltaTime);
        }
        else
        {
            // En el aire: volver poco a poco a la posición vertical
            Quaternion upright = Quaternion.FromToRotation(transform.up, Vector3.up) * transform.rotation;
            transform.rotation = Quaternion.Slerp(transform.rotation, upright, 2f * Time.deltaTime);
        }
    }

    void UpdateVisuals(float forwardSpeed)
    {
        if (kartModel != null)
        {
            // Respeta la rotación original del modelo y solo le suma el giro del derrape
            float targetYaw = drifting ? driftDirection * driftModelAngle : 0f;
            Quaternion targetRot = Quaternion.Euler(0f, targetYaw, 0f) * baseModelRotation;
            kartModel.localRotation = Quaternion.Slerp(kartModel.localRotation, targetRot, 8f * Time.deltaTime);
        }

        float wheelSteerTarget = steerInput * maxWheelSteerAngle;
        currentWheelSteer = Mathf.Lerp(currentWheelSteer, wheelSteerTarget, 10f * Time.deltaTime);
        wheelSpinAngle += forwardSpeed / (2f * Mathf.PI * wheelRadius) * 360f * Time.deltaTime
                          * (invertWheelSpin ? -1f : 1f);
        wheelSpinAngle %= 360f;

        if (allWheels == null || baseWheelRotations == null || kartModel == null) return;

        // Ejes "reales" del kart (arriba y derecha), sin importar cómo venga orientado el modelo
        Quaternion frame = kartModel.rotation * Quaternion.Inverse(baseModelRotation);
        Vector3 up = frame * Vector3.up;
        Vector3 right = frame * Vector3.right;

        for (int i = 0; i < allWheels.Length; i++)
        {
            Transform w = allWheels[i];
            if (w == null) continue;

            Quaternion worldBase = (w.parent != null ? w.parent.rotation : Quaternion.identity)
                                   * baseWheelRotations[i];
            Quaternion rot = Quaternion.AngleAxis(wheelSpinAngle, right) * worldBase;

            if (frontWheels != null && System.Array.IndexOf(frontWheels, w) >= 0)
                rot = Quaternion.AngleAxis(currentWheelSteer, up) * rot;

            w.rotation = rot;
        }
    }

    void ReadInput()
    {
#if ENABLE_INPUT_SYSTEM
        float t = 0f, s = 0f;
        bool held = false, pressed = false;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) t += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) t -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) s += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) s -= 1f;
            held |= kb.spaceKey.isPressed;
            pressed |= kb.spaceKey.wasPressedThisFrame;
        }
        var gp = Gamepad.current;
        if (gp != null)
        {
            t += gp.rightTrigger.ReadValue() - gp.leftTrigger.ReadValue();
            s += gp.leftStick.x.ReadValue();
            held |= gp.rightShoulder.isPressed;
            pressed |= gp.rightShoulder.wasPressedThisFrame;
        }
        throttleInput = Mathf.Clamp(t, -1f, 1f);
        steerInput = Mathf.Clamp(s, -1f, 1f);
        driftHeld = held;
        driftPressed = pressed;
#else
        throttleInput = Input.GetAxis("Vertical");
        steerInput = Input.GetAxis("Horizontal");
        driftHeld = Input.GetKey(KeyCode.Space);
        driftPressed = Input.GetKeyDown(KeyCode.Space);
#endif
    }

    Vector3 GetVelocity()
    {
#if UNITY_6000_0_OR_NEWER
        return sphere.linearVelocity;
#else
        return sphere.velocity;
#endif
    }
}