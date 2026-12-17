using System.Collections.Generic;
using CablePhysics;
using UnityEngine;

// Debugger untuk mendeteksi dorongan pada Player (CharacterController).
// Pasang ke objek PlayerCapsule. Semua temuan dicatat ke Console dengan prefix [PushDetector].
//
// Tiga pemeriksaan:
// 1. Lonjakan kecepatan: perpindahan Player antar LateUpdate yang terlalu besar dibanding
//    kecepatan normal (jalan/sprint/lompat/jatuh). Ini tanda teleport atau dorongan fisika.
// 2. Kontak kabel: OnControllerColliderHit yang mengenai collider milik PhysicsCable.
// 3. Tembus kabel: setiap frame, cek apakah kapsul Player sedang tumpang tindih dengan
//    collider kabel, lengkap dengan arah dan kedalaman penetrasi (dorongan depenetrasi).

[RequireComponent(typeof(CharacterController))]
public class PlayerPushDetector : MonoBehaviour {
    [Header("Deteksi Lonjakan Kecepatan (m/s)")]
    [Tooltip("Kecepatan horizontal maksimum yang dianggap normal. Sprint di FPC = 6, beri margin.")]
    public float maxHorizontalSpeed = 9f;
    [Tooltip("Kecepatan naik maksimum yang dianggap normal (lompat).")]
    public float maxUpSpeed = 8f;
    [Tooltip("Kecepatan turun maksimum yang dianggap normal (jatuh bebas).")]
    public float maxDownSpeed = 40f;

    [Header("Deteksi Tembus Kabel")]
    public bool checkCableOverlap = true;
    [Tooltip("Layer yang diperiksa untuk tumpang tindih. Default: semua layer.")]
    public LayerMask overlapMask = ~0;

    [Header("Log")]
    [Tooltip("Jeda minimum (detik) antar log dengan tipe yang sama, agar Console tidak banjir.")]
    public float logCooldown = 0.25f;
    [Tooltip("Catat juga setiap sampel kecepatan (sangat ramai).")]
    public bool logEverySample = false;

    CharacterController cc;
    Vector3 lastPos;
    float lastTime;
    int frame;
    int pushCount;
    readonly Collider[] overlaps = new Collider[32];
    readonly Dictionary<string, float> lastLogTimes = new Dictionary<string, float>();

    void Awake() {
        cc = GetComponent<CharacterController>();
    }

    void Start() {
        lastPos = transform.position;
        lastTime = Time.time;
    }

    void LateUpdate() {
        frame++;

        Vector3 p = transform.position;
        float dt = Time.time - lastTime;
        Vector3 delta = p - lastPos;

        lastPos = p;
        lastTime = Time.time;

        if (dt <= 0f) {
            return;
        }

        Vector3 v = delta / dt;
        Vector3 horizontal = new Vector3(v.x, 0f, v.z);

        if (logEverySample) {
            Debug.Log($"[PushDetector] sample frame={frame} t={Time.time:F2} pos={Fmt(p)} v={Fmt(v)}", this);
        }

        if (horizontal.magnitude > maxHorizontalSpeed) {
            ReportPush("LONJAKAN HORIZONTAL",
                $"kecepatan={horizontal.magnitude:F2} m/s (batas {maxHorizontalSpeed}) " +
                $"dari={Fmt(lastPos - delta)} ke={Fmt(p)} delta={Fmt(delta)} dt={dt:F3}s", this);
        }

        if (v.y > maxUpSpeed) {
            ReportPush("LONJAKAN NAIK",
                $"kecepatan Y={v.y:F2} m/s (batas {maxUpSpeed}) pos={Fmt(p)}", this);
        } else if (v.y < -maxDownSpeed) {
            ReportPush("LONJAKAN TURUN",
                $"kecepatan Y={v.y:F2} m/s (batas {-maxDownSpeed}) pos={Fmt(p)}", this);
        }

        if (checkCableOverlap) {
            CheckCableOverlap();
        }
    }

    // Dipanggil CharacterController saat menabrak collider saat Move().
    void OnControllerColliderHit(ControllerColliderHit hit) {
        PhysicsCable cable = hit.collider.GetComponentInParent<PhysicsCable>();

        if (cable != null) {
            ReportPush("KONTAK KABEL",
                $"collider='{hit.collider.name}' kabel='{cable.name}' normal={Fmt(hit.normal)} " +
                $"moveDir={Fmt(hit.moveDirection)} pos={Fmt(transform.position)}", hit.collider);
        }
    }

    void CheckCableOverlap() {
        Vector3 center = transform.TransformPoint(cc.center);
        float halfSegment = Mathf.Max(0f, cc.height * 0.5f - cc.radius);
        Vector3 up = transform.up;
        Vector3 top = center + up * halfSegment;
        Vector3 bottom = center - up * halfSegment;

        int count = Physics.OverlapCapsuleNonAlloc(
            bottom, top, cc.radius, overlaps, overlapMask, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < count; i++) {
            Collider col = overlaps[i];

            if (col == null || col.transform.IsChildOf(transform)) {
                continue;
            }

            PhysicsCable cable = col.GetComponentInParent<PhysicsCable>();

            if (cable == null) {
                continue;
            }

            Vector3 dir;
            float dist;
            bool penetrating = Physics.ComputePenetration(
                cc, transform.position, transform.rotation,
                col, col.transform.position, col.transform.rotation,
                out dir, out dist);

            string info = penetrating
                ? $"arah dorong={Fmt(dir)} kedalaman={dist:F3} m"
                : "tumpang tindih (penetrasi tidak terhitung)";

            ReportPush("TEMBUS KABEL",
                $"collider='{col.name}' kabel='{cable.name}' {info} pos={Fmt(transform.position)}", col);
        }
    }

    void ReportPush(string type, string detail, Object context) {
        pushCount++;
        float now = Time.time;

        if (lastLogTimes.TryGetValue(type, out float last) && now - last < logCooldown) {
            return;
        }

        lastLogTimes[type] = now;
        Debug.LogWarning($"[PushDetector] #{pushCount} {type} frame={frame} t={now:F2} | {detail}", context);
    }

    static string Fmt(Vector3 v) => $"({v.x:F3}, {v.y:F3}, {v.z:F3})";
}