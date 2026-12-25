// PlayerController: Third/First-Person-Bewegung fuer die Fiebertraum-Stadt.
// WASD = Laufen, Shift = Sprinten, Leertaste = Sprung, Maus = umschauen,
// F = Between First- und Third-Person.
using System.Collections.Generic;
using UnityEngine;

public class PlayerController : MonoBehaviour
{
    [Header("Bewegung")]
    public float walkSpeed = 4.5f;
    public float runSpeed = 9f;
    public float jumpSpeed = 6.5f;
    public float gravity = -18f;

    [Header("Kamera")]
    public float mouseSensitivity = 2.2f;
    public float cameraDistance = 4.5f;
    public float pitchMin = -45f;
    public float pitchMax = 60f;

    [Header("Animation")]
    public float limbSwing = 0.6f;
    public float limbSpeed = 10f;

    CharacterController cc;
    Camera cam;
    Transform armL, armR, legL, legR, torso;
    List<Renderer> visuals = new List<Renderer>();
    List<DreamOrb> orbs = new List<DreamOrb>();
    int orbTotal;
    int collected;
    bool firstPerson;
    float yaw;
    float pitch = -12f;
    float vy;
    float animPhase;

    void Awake()
    {
        cc = GetComponent<CharacterController>();
        cam = GetComponentInChildren<Camera>();
        if (cam == null)
        {
            var cg = new GameObject("PlayerCam");
            cg.transform.parent = transform;
            cam = cg.AddComponent<Camera>();
        }
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 3000f;
        cam.fieldOfView = 60f;

        EnsureParts();

        if (Application.isPlaying)
        {
            // Szenekamera aus, nur Playerkamera rendert
            foreach (var c in FindObjectsByType<Camera>(FindObjectsInactive.Exclude))
                if (c != cam) c.enabled = false;
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }
    }

    void EnsureParts()
    {
        if (armL == null) armL = transform.Find("ArmL");
        if (armR == null) armR = transform.Find("ArmR");
        if (legL == null) legL = transform.Find("LegL");
        if (legR == null) legR = transform.Find("LegR");
        if (torso == null) torso = transform.Find("Torso");
        if (visuals.Count == 0)
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                visuals.Add(r);
        if (orbs.Count == 0)
        {
            orbs.AddRange(FindObjectsByType<DreamOrb>(FindObjectsInactive.Include));
            orbTotal = orbs.Count;
        }
    }

    void Update()
    {
        EnsureParts();

        if (Input.GetKeyDown(KeyCode.F)) ToggleView();

        // Mauschauen
        yaw += Input.GetAxis("Mouse X") * mouseSensitivity;
        pitch -= Input.GetAxis("Mouse Y") * mouseSensitivity;
        pitch = Mathf.Clamp(pitch, pitchMin, pitchMax);
        Quaternion camRot = Quaternion.Euler(pitch, yaw, 0f);

        // Bewegung relativ zur Kamerayaw
        Vector3 wish = new Vector3(Input.GetAxis("Horizontal"), 0f, Input.GetAxis("Vertical"));
        Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 move = rot * wish;
        float inputMag = Mathf.Min(wish.magnitude, 1f);
        if (move.sqrMagnitude > 1f) move.Normalize();

        bool run = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        float speed = run ? runSpeed : walkSpeed;

        // Schwerkraft + Sprung
        if (cc.isGrounded && vy < 0f) vy = -1f;
        vy += gravity * Time.deltaTime;
        if (cc.isGrounded && Input.GetKeyDown(KeyCode.Space)) vy = jumpSpeed;

        Vector3 vel = move * speed + Vector3.up * vy;
        cc.Move(vel * Time.deltaTime);

        // Koerper schaut in Laufrichtung
        if (!firstPerson && move.sqrMagnitude > 0.001f)
        {
            Quaternion target = Quaternion.LookRotation(new Vector3(move.x, 0f, move.z), Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, target, 12f * Time.deltaTime);
        }

        AnimateLimbs(inputMag, run, cc.isGrounded);

        // Traumorphs einsammeln
        foreach (var o in orbs)
        {
            if (o == null || o.collected) continue;
            if ((o.transform.position - transform.position).sqrMagnitude < 2.25f)
            {
                o.collected = true;
                o.gameObject.SetActive(false);
                collected++;
            }
        }

        // Kamera: First-Person am Kopf, Third-Person orbit
        if (firstPerson)
        {
            cam.transform.SetPositionAndRotation(
                transform.position + Vector3.up * 1.6f + camRot * Vector3.forward * 0.08f, camRot);
        }
        else
        {
            Vector3 pivot = transform.position + Vector3.up * 1.55f;
            Vector3 camPos = pivot - camRot * (Vector3.forward * cameraDistance);
            if (camPos.y < 0.25f) camPos.y = 0.25f;
            cam.transform.SetPositionAndRotation(camPos, camRot);
        }
    }

    // Prozedurale Lauf-Animation: Gliedmassen schwingen, Idle-Atemzug
    void AnimateLimbs(float inputMag, bool run, bool grounded)
    {
        float amp = inputMag * (run ? limbSwing * 1.4f : limbSwing);
        if (inputMag > 0.01f)
            animPhase += Time.deltaTime * limbSpeed * (run ? 1.6f : 1.0f);
        float swing = Mathf.Sin(animPhase) * amp;
        float idle = (grounded && inputMag < 0.01f) ? Mathf.Sin(Time.time * 1.7f) * 0.03f : 0f;

        if (armL != null) armL.localRotation = Quaternion.Euler(-swing + idle, 0f, 0f);
        if (armR != null) armR.localRotation = Quaternion.Euler(swing + idle, 0f, 0f);
        if (legL != null) legL.localRotation = Quaternion.Euler(swing + idle, 0f, 0f);
        if (legR != null) legR.localRotation = Quaternion.Euler(-swing + idle, 0f, 0f);
        if (torso != null) torso.localRotation = Quaternion.Euler(idle * 0.5f, 0f, 0f);
    }

    void ToggleView()
    {
        firstPerson = !firstPerson;
        foreach (var r in visuals) r.enabled = !firstPerson;
    }

    void OnGUI()
    {
        GUI.Label(new Rect(14, 12, 320, 24),
            "Traumorphs: " + collected + " / " + orbTotal +
            "   [WASD bewegen, Shift sprinten, Leertaste springen, F Ansicht]");
    }
}