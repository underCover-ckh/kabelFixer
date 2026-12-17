using System;
using System.Collections.Generic;
using UnityEngine;
using CablePhysics;

public class MouseCableGrabber : MonoBehaviour {
    [SerializeField] private Camera mainCamera;
    [SerializeField] private float maxGrabDistance = 100f;

    [Header("Scroll Depth")]
    [SerializeField] private float scrollSpeed = 2f;
    [SerializeField] private float minDepth = 0.5f;
    [SerializeField] private float maxDepth = 20f;

    [Header("Debug")]
    [SerializeField] private MousePosition3D mousePosition3D;
    [SerializeField] private bool logWhileHolding = false;

    private Transform grabTarget;
    private CableAttachment held;
    private float grabDepth;

    private static readonly List<MouseCableGrabber> ActiveGrabbers = new List<MouseCableGrabber>();

    public CableAttachment HeldAttachment => held;

    /// <summary>Ujung kabel yang sedang dipegang oleh MouseCableGrabber mana pun (jika ada).</summary>
    public static CableAttachment GetAnyHeldAttachment() {
        for (int i = 0; i < ActiveGrabbers.Count; i++) {
            MouseCableGrabber grabber = ActiveGrabbers[i];
            if (grabber != null && grabber.held != null) {
                return grabber.held;
            }
        }

        return null;
    }

    /// <summary>Lepas catatan genggaman tanpa memanggil Drop (dipakai saat kabel dipindah ke ObjectGrabPoint / socket).</summary>
    public static bool ReleaseIfHolding(CableAttachment attachment) {
        if (attachment == null) {
            return false;
        }

        bool released = false;

        for (int i = 0; i < ActiveGrabbers.Count; i++) {
            MouseCableGrabber grabber = ActiveGrabbers[i];
            if (grabber != null && grabber.held == attachment) {
                grabber.held = null;
                released = true;
            }
        }

        return released;
    }

    private void Awake() {
        grabTarget = new GameObject("MouseGrabTarget").transform;
    }

    private void OnEnable() {
        if (!ActiveGrabbers.Contains(this)) {
            ActiveGrabbers.Add(this);
        }
    }

    private void Update() {
        

        if (Input.GetMouseButtonDown(0)) {
            TryGrab();
        }

        if (held != null) {
            if (Input.GetMouseButton(0)) {
                // Scroll mengubah depth (sumbu Z dari kamera)
                float scroll = Input.GetAxis("Mouse ScrollWheel");
                grabDepth = Mathf.Clamp(grabDepth + scroll * scrollSpeed, minDepth, maxDepth);

                Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);
                grabTarget.position = ray.GetPoint(grabDepth);

                if (logWhileHolding && mousePosition3D != null) {
                    Debug.Log($"[Grab] MousePosition: {mousePosition3D.GetMousePosition()} | Target: {grabTarget.position} | Depth: {grabDepth}", this);
                }
            } else {
                Release();
            }
        }
    }

    private void TryGrab() {
        // Kabel yang sedang dipegang PlayerInteract (tersimpan di ObjectGrabPoint)
        // tidak boleh direbut oleh MouseCableGrabber.
        if (PlayerInteract.Instance != null &&
            PlayerInteract.Instance.GetHeldCableAttachment() != null) {
            return;
        }

        Ray ray = mainCamera.ScreenPointToRay(Input.mousePosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, maxGrabDistance);

        if (hits.Length == 0) {
            Debug.Log("Raycast tidak mengenai apa pun");
            return;
        }

        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (RaycastHit hit in hits) {
            // Klik pada badan/titik kabel diarahkan ke CableAttachment kabel itu
            // (sama seperti Interact di mode FPS). Tanpa ini, klik harus tepat
            // mengenai collider kecil di ujung kabel dan hampir selalu meleset.
            CableAttachment attachment = PhysicsCable.ResolveAttachmentFromHit(hit, true);
            if (attachment == null) continue;

            if (attachment.Grabbable == null) {
                Debug.Log("CableAttachment ditemukan di " + attachment.name + ", tapi Grabbable kosong", attachment);
                continue;
            }

            // Ujung yang sudah tercolok, sedang dipegang lewat ObjectGrabPoint,
            // atau kabel yang sudah diikat (Tied) tidak boleh direbut dengan klik kiri
            // (bisa melepas colokan/ikatan yang baru masuk).
            if (attachment.IsAttached || attachment.IsGrabbedByObjectGrabbable) {
                continue;
            }

            CableTidyController tidy = attachment.GetComponentInParent<CableTidyController>();
            if (tidy != null && tidy.IsTidied) {
                continue;
            }

            if (held != null) {
                Release();
            }

            held = attachment;
            grabDepth = Mathf.Clamp(hit.distance, minDepth, maxDepth);
            grabTarget.position = ray.GetPoint(grabDepth);
            held.GrabWithObjectGrabbable(grabTarget);

            Debug.Log($"Grab: {attachment.name} | Depth: {grabDepth}", attachment);
            if (mousePosition3D != null) {
                Debug.Log($"[Grab] MousePosition saat klik: {mousePosition3D.GetMousePosition()}", this);
            }
            return;
        }

        Debug.Log("Tidak ada CableAttachment di jalur raycast");
    }

    private void Release() {
        if (held != null) {
            held.DropFromObjectGrabbable();
            held = null;
        }
    }

    private void OnDisable() {
        Release();
        ActiveGrabbers.Remove(this);
    }
}