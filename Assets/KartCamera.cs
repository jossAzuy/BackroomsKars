using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Cámara en tercera persona para el kart, con control limitado del jugador.
/// - Sigue al kart con un poco de retraso.
/// - El jugador puede mirar alrededor (mouse / stick derecho) dentro de unos límites.
/// - Si deja de mover la cámara, ésta vuelve sola detrás del kart.
/// - Botón para mirar rápido hacia atrás (Q / R3).
/// - FOV y una vibración ligera que aumentan con la velocidad.
/// - Evita atravesar paredes y pilares.
///
/// Ponla en la Main Camera (NO como hija del kart).
/// </summary>
[RequireComponent(typeof(Camera))]
public class KartCamera : MonoBehaviour
{
    [Header("Objetivo")]
    public KartController kart;

    [Header("Posición")]
    public float distance = 5.5f;
    public float pivotHeight = 1.2f;        // punto del kart al que mira la cámara
    public float defaultPitch = 12f;        // inclinación normal hacia abajo (grados)
    public float lookAhead = 1.5f;          // mira un poco por delante cuando va centrada
    public float extraDistanceAtSpeed = 1.2f;

    [Header("Seguimiento")]
    public float followSmoothTime = 0.08f;  // retraso de la posición
    public float yawFollowSpeed = 5f;       // qué tan rápido se acomoda detrás del kart

    [Header("Control del jugador")]
    [Tooltip("Desactivado: el jugador solo puede mirar atrás. Activado: también puede mirar alrededor con límites.")]
    public bool allowFreeLook = false;
    public float mouseSensitivity = 0.12f;
    public float stickSensitivity = 160f;   // grados por segundo
    public float maxYawOffset = 110f;       // cuánto puede girar a los lados
    public float minPitch = -5f;            // cuánto puede mirar hacia arriba
    public float maxPitch = 35f;            // cuánto puede mirar hacia abajo
    public float recenterDelay = 1.2f;      // segundos sin mover antes de recentrar
    public float recenterSpeed = 3f;
    public bool lockCursor = true;

    [Header("Mirar atrás")]
    public float lookBackBlendSpeed = 12f;  // más alto = gira más rápido
    public float lookBackPitch = 8f;

    [Header("Sensación de velocidad")]
    public float baseFOV = 60f;
    public float maxSpeedFOV = 72f;
    public float boostFOVExtra = 8f;
    public float speedForMax = 20f;
    public float shakeAmount = 0.04f;       // 0 = sin vibración
    public float shakeFrequency = 18f;

    [Header("Colisión con paredes")]
    public LayerMask obstacleLayers = ~0;
    public float cameraRadius = 0.3f;

    Camera cam;
    Vector3 pivot, pivotVelocity;
    float baseYaw;                 // yaw que sigue al kart
    float yawOffset, pitchOffset;  // lo que controla el jugador
    float idleTimer;
    float lookBackBlend;

    void Awake()
    {
        cam = GetComponent<Camera>();
    }

    void Start()
    {
        if (kart != null)
        {
            baseYaw = kart.transform.eulerAngles.y;
            pivot = kart.transform.position + Vector3.up * pivotHeight;
        }
        if (lockCursor)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    void LateUpdate()
    {
        if (kart == null) return;
        float dt = Time.deltaTime;

        ReadLookInput(out Vector2 look, out bool lookBackHeld);
        if (!allowFreeLook) look = Vector2.zero;

        // --- Control del jugador con límites ---
        if (look.sqrMagnitude > 0.0001f)
        {
            yawOffset = Mathf.Clamp(yawOffset + look.x, -maxYawOffset, maxYawOffset);
            pitchOffset = Mathf.Clamp(pitchOffset - look.y, minPitch - defaultPitch, maxPitch - defaultPitch);
            idleTimer = 0f;
        }
        else
        {
            idleTimer += dt;
            if (idleTimer > recenterDelay)
            {
                yawOffset = Mathf.Lerp(yawOffset, 0f, recenterSpeed * dt);
                pitchOffset = Mathf.Lerp(pitchOffset, 0f, recenterSpeed * dt);
            }
        }

        // --- Mirar atrás ---
        lookBackBlend = Mathf.MoveTowards(lookBackBlend, lookBackHeld ? 1f : 0f, lookBackBlendSpeed * dt);
        float lb = Mathf.SmoothStep(0f, 1f, lookBackBlend);

        // --- Seguir al kart con retraso ---
        baseYaw = Mathf.LerpAngle(baseYaw, kart.transform.eulerAngles.y, yawFollowSpeed * dt);
        Vector3 targetPivot = kart.transform.position + Vector3.up * pivotHeight;
        pivot = Vector3.SmoothDamp(pivot, targetPivot, ref pivotVelocity, followSmoothTime);

        float speed = Mathf.Max(0f, kart.ForwardSpeed);
        float speed01 = Mathf.Clamp01(speed / speedForMax);

        // --- Ángulos finales ---
        float yaw = baseYaw + Mathf.Lerp(yawOffset, 180f, lb);
        float pitch = Mathf.Lerp(defaultPitch + pitchOffset, lookBackPitch, lb);
        Quaternion orbit = Quaternion.Euler(pitch, yaw, 0f);

        float d = distance + extraDistanceAtSpeed * speed01;
        Vector3 desired = pivot - orbit * Vector3.forward * d;
        desired = AvoidObstacles(pivot, desired);
        transform.position = desired;

        // Mira al kart; cuando va centrada, un poco por delante
        float centered = (1f - Mathf.Clamp01(Mathf.Abs(yawOffset) / 30f)) * (1f - lb);
        Vector3 lookTarget = pivot + kart.transform.forward * lookAhead * centered;
        Quaternion rot = Quaternion.LookRotation(lookTarget - transform.position, Vector3.up);

        // Vibración ligera con la velocidad (y más con turbo)
        float shake = shakeAmount * speed01 * (kart.IsBoosting ? 2f : 1f);
        if (shake > 0f)
        {
            float t = Time.time * shakeFrequency;
            rot *= Quaternion.Euler(
                (Mathf.PerlinNoise(t, 0f) - 0.5f) * shake * 20f,
                (Mathf.PerlinNoise(0f, t) - 0.5f) * shake * 20f,
                0f);
        }
        transform.rotation = rot;

        // FOV dinámico
        float targetFOV = Mathf.Lerp(baseFOV, maxSpeedFOV, speed01);
        if (kart.IsBoosting) targetFOV += boostFOVExtra;
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, targetFOV, 4f * dt);
    }

    Vector3 AvoidObstacles(Vector3 origin, Vector3 desired)
    {
        Vector3 dir = desired - origin;
        float dist = dir.magnitude;
        if (dist < 0.01f) return desired;

        RaycastHit[] hits = Physics.SphereCastAll(origin, cameraRadius, dir / dist, dist,
                                                  obstacleLayers, QueryTriggerInteraction.Ignore);
        float closest = dist;
        foreach (var h in hits)
        {
            // Ignora al propio kart y su esfera
            if (h.transform.IsChildOf(kart.transform) || h.rigidbody == kart.sphere) continue;
            if (h.distance > 0f && h.distance < closest) closest = h.distance;
        }
        return origin + dir / dist * Mathf.Max(closest - 0.1f, 0.6f);
    }

    void ReadLookInput(out Vector2 look, out bool lookBack)
    {
        look = Vector2.zero;
        lookBack = false;
        float dt = Time.deltaTime;
#if ENABLE_INPUT_SYSTEM
        var mouse = Mouse.current;
        if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            look += mouse.delta.ReadValue() * mouseSensitivity;

        var gp = Gamepad.current;
        if (gp != null)
        {
            Vector2 stick = gp.rightStick.ReadValue();
            if (stick.magnitude > 0.15f) look += stick * stickSensitivity * dt;
            lookBack |= gp.rightStickButton.isPressed;
        }

        var kb = Keyboard.current;
        if (kb != null)
        {
            lookBack |= kb.qKey.isPressed;
            if (kb.escapeKey.wasPressedThisFrame) SetCursorLocked(false);
        }
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && lockCursor) SetCursorLocked(true);
#else
        if (Cursor.lockState == CursorLockMode.Locked)
            look += new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * mouseSensitivity * 10f;
        lookBack = Input.GetKey(KeyCode.Q);
        if (Input.GetKeyDown(KeyCode.Escape)) SetCursorLocked(false);
        if (Input.GetMouseButtonDown(0) && lockCursor) SetCursorLocked(true);
#endif
    }

    void SetCursorLocked(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }
}