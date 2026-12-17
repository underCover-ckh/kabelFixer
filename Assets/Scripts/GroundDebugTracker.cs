using System.Linq;
using System.Reflection;
using UnityEngine;

[RequireComponent(typeof(CharacterController))]
public class GroundDebugTracker : MonoBehaviour {
    [Tooltip("Catat setiap frame (bisa sangat ramai). Nonaktifkan jika hanya ingin event penting.")]
    public bool logEverySample = false;
    [Tooltip("Jarak lompatan per frame yang dianggap teleport/dorongan.")]
    public float jumpThreshold = 0.5f;
    [Tooltip("Peringatan jika Y di bawah nilai ini.")]
    public float fallWarnY = -2f;
    [Tooltip("Panjang raycast ke bawah untuk mencari lantai.")]
    public float rayLength = 10f;
    public LayerMask groundMask = ~0;

    CharacterController cc;
    Component fpc;
    FieldInfo groundedField;
    bool lastGrounded;
    Vector3 lastPos;
    bool warnedFall;
    int frame;
    float nextSampleTime;

    void Awake() {
        cc = GetComponent<CharacterController>();

        // Cari field bool "Grounded" di komponen mana pun (mis. FirstPersonController).
        foreach (var c in GetComponents<MonoBehaviour>()) {
            var f = c.GetType().GetField("Grounded",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (f != null && f.FieldType == typeof(bool)) {
                fpc = c;
                groundedField = f;
                break;
            }
        }

        if (groundedField == null)
            Debug.LogWarning("[GroundDebug] Field 'Grounded' tidak ditemukan, memakai CharacterController.isGrounded.", this);
    }

    void Start() {
        lastGrounded = ReadGrounded();
        lastPos = transform.position;
        Debug.Log($"[GroundDebug] START t={Time.time:F2} pos={Fmt(lastPos)} grounded={lastGrounded} " +
                  $"cc.isGrounded={cc.isGrounded} source={(groundedField != null ? fpc.GetType().Name + ".Grounded" : "cc.isGrounded")}", this);
    }

    void Update() {
        frame++;
        Vector3 p = transform.position;
        bool g = ReadGrounded();

        // 1. Perubahan status Grounded
        if (g != lastGrounded) {
            Debug.Log($"[GroundDebug] frame={frame} t={Time.time:F2} GROUNDED {lastGrounded} -> {g} pos={Fmt(p)}", this);
            LogBelow(g ? "Setelah GROUNDED" : "Saat TIDAK GROUNDED");
            lastGrounded = g;
        }

        // 2. Lompatan posisi (teleport / didorong)
        float jump = Vector3.Distance(p, lastPos);
        if (jump > jumpThreshold) {
            Debug.LogWarning($"[GroundDebug] frame={frame} t={Time.time:F2} JUMP {jump:F2}m {Fmt(lastPos)} -> {Fmt(p)} grounded={g}", this);
        }

        // 3. Peringatan jatuh terlalu dalam
        if (p.y < fallWarnY && !warnedFall) {
            warnedFall = true;
            Debug.LogError($"[GroundDebug] frame={frame} t={Time.time:F2} JATUH pos={Fmt(p)} grounded={g}", this);
            LogBelow("Saat JATUH");
        } else if (p.y >= fallWarnY) {
            warnedFall = false;
        }

        // 4. Sampel periodik (opsional)
        if (logEverySample && Time.time >= nextSampleTime) {
            nextSampleTime = Time.time + 0.25f;
            Debug.Log($"[GroundDebug] sample t={Time.time:F2} pos={Fmt(p)} grounded={g} vel={cc.velocity.y:F2}", this);
        }

        lastPos = p;
    }

    bool ReadGrounded() {
        if (groundedField != null && fpc != null)
            return (bool)groundedField.GetValue(fpc);
        return cc.isGrounded;
    }

    // Raycast ke bawah dari atas karakter, mengabaikan collider milik karakter sendiri.
    void LogBelow(string tag) {
        var own = new System.Collections.Generic.HashSet<Collider>(GetComponentsInChildren<Collider>());
        Vector3 origin = transform.position + Vector3.up * 2f;

        var hits = Physics.RaycastAll(origin, Vector3.down, rayLength + 2f, groundMask, QueryTriggerInteraction.Ignore)
            .Where(h => !own.Contains(h.collider))
            .OrderBy(h => h.distance)
            .ToArray();

        if (hits.Length > 0) {
            var h = hits[0];
            Debug.Log($"[GroundDebug] {tag}: lantai='{h.collider.name}' layer={LayerMask.LayerToName(h.collider.gameObject.layer)} " +
                      $"y={h.point.y:F3} jarak={h.distance:F2}", h.collider);
        } else {
            Debug.LogWarning($"[GroundDebug] {tag}: TIDAK ADA COLLIDER di bawah dalam {rayLength}m", this);
        }
    }

    static string Fmt(Vector3 v) => $"({v.x:F3}, {v.y:F3}, {v.z:F3})";
}