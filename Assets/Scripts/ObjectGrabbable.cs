using UnityEngine;

public class ObjectGrabbable : MonoBehaviour {

    protected Transform objectGrabPointTransform;
    protected Rigidbody objectRigidbody;
    protected Collider objectCollider;

    // False selama objek digenggam oleh PhysicsCable: posisi diurus simulasi kabel,
    // bukan ditempel langsung ke GrabPoint. Mencegah jarak antar Point berubah.
    private bool followGrabPoint = true;

    protected virtual void Awake() {
        objectRigidbody = GetComponent<Rigidbody>();
        objectCollider = GetComponent<Collider>();
    }

    public virtual void Grab(Transform grabPoint) {
        objectGrabPointTransform = grabPoint;

        if (objectRigidbody != null) {
            objectRigidbody.useGravity = false;
            objectRigidbody.isKinematic = true; // Nonaktifkan fisika saat dipegang
        }

        // Matikan collider agar tidak menabrak / mendorong Player
        if (objectCollider != null) {
            objectCollider.enabled = false;
        }
    }

    // Atur apakah Transform mengikuti GrabPoint secara langsung.
    // Set false jika posisi digerakkan oleh sistem lain (mis. simulasi PhysicsCable).
    public void SetFollowGrabPoint(bool follow) {
        followGrabPoint = follow;
    }

    public virtual void Drop() {
        objectGrabPointTransform = null;
        followGrabPoint = true;

        if (objectRigidbody != null) {
            objectRigidbody.useGravity = true;
            objectRigidbody.isKinematic = false; // Aktifkan fisika kembali
        }

        // SANGAT PENTING: Aktifkan kembali collider agar Raycast bisa mendeteksi objek ini lagi!
        if (objectCollider != null) {
            objectCollider.enabled = true;
        }

        // Pastikan script tetap aktif
        this.enabled = true;
    }

    protected virtual void LateUpdate() {
        // Mengikuti posisi GrabPoint tangan Player jika sedang dipegang
        if (objectGrabPointTransform != null && followGrabPoint) {
            transform.position = objectGrabPointTransform.position;
            transform.rotation = objectGrabPointTransform.rotation;
        }
    }
}