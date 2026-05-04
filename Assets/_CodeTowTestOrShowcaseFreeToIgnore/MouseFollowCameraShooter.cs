using Unity.Mathematics;
using UnityEngine;
using Random = UnityEngine.Random;

public sealed class MouseFollowCameraShooter : MonoBehaviour {
    [Header("Camera Look Settings")] [Tooltip("Maximum angle deviation from initial forward direction in degrees")]
    public float maxTiltAngle = 30f;

    [Header("Shooting Settings")] public GameObject[] bulletPrefabs = new GameObject[3]; // Assign 3 prefabs in Inspector
    public float bulletSpeed = 20f;
    public float fireRate = 0.2f;

    // [Header("Raycast Settings")]
    // public float maxRayDistance = 100f; // For hitting distant objects

    private Camera cam;
    public Transform Target;
    private Vector3 initialForward;
    private int currentBulletIndex = 0;
    private float nextFireTime = 0f;

    void Start() {
        cam = GetComponent<Camera>();
        if (cam == null)
            cam = gameObject.AddComponent<Camera>();

        // Store the initial forward direction in world space
        initialForward = transform.forward;

        // Keep mouse visible
        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;
    }

    void Update() {
        HandleBulletSwitching();
        HandleShooting();
        UpdateCameraLook();
    }

    void LateUpdate() {
        float Scale = transform.lossyScale.x;
        Vector3 P = transform.position;
        if (Random.value > 0.5f) {
            for (int i = 0; i < 100; i++) {
                float3 Target = (float3)transform.forward * (100 * Scale) + (float3)Random.insideUnitSphere * Scale;
                if (CollisionCalculatorManager.RaycastNow((float3)P, Target, float.MaxValue, out CollisionResult Result)) {
                    Debug.DrawLine(P, Result.Position());
                } else {
                    Debug.DrawLine(P, Target, Color.red);
                }
            }
        } else {
            RaycastRequest[] R = new RaycastRequest[100];
            for (int i = 0; i < 100; i++) {
                float3 Target = (float3)transform.forward * (100 * Scale) + (float3)Random.insideUnitSphere * Scale;
                R[i] = new RaycastRequest((float3)P, Target, float.MaxValue, (ManualSkinnedMesh, TriangleIndex, TriangleBarycentric, CollisionResult) => {
                    if (CollisionResult.Hit) {
                        Debug.DrawLine(P, CollisionResult.Position());
                    } else {
                        Debug.DrawLine(P, Target, Color.red);
                    }
                });
                R[i].Request.EndPosition = Target;
            }
            CollisionCalculatorManager.BatchRaycastNow(R);//about 3~4x faster. I think it should be 6~7x faster but I don't get why it is not. Total multi thread time is 10~ms longer than single thread
        }
        // if (CollisionCalculatorManager.RaycastNow((float3)P, (float3)transform.forward * (100 * Scale), float.MaxValue, out CollisionResult Result)) {
        //     Debug.DrawLine(P, Result.Position());
        // }
    }

    void HandleBulletSwitching() {
        if (Input.GetKeyDown(KeyCode.Alpha1))
            currentBulletIndex = 0;
        else if (Input.GetKeyDown(KeyCode.Alpha2))
            currentBulletIndex = 1;
        else if (Input.GetKeyDown(KeyCode.Alpha3))
            currentBulletIndex = 2;
    }

    void HandleShooting() {
        if (Input.GetMouseButton(0) && Time.time >= nextFireTime) {
            nextFireTime = Time.time + fireRate;
            ShootBullet();
        }
    }

    void ShootBullet() {
        if (bulletPrefabs[currentBulletIndex] == null) {
            Debug.LogWarning("Bullet prefab " + currentBulletIndex + " is not assigned!");
            return;
        }

        // Get target point in 3D space from mouse position
        Vector3 targetPoint = GetMouseWorldPoint();

        // Spawn bullet at camera position
        GameObject bullet = Instantiate(bulletPrefabs[currentBulletIndex], transform.position, Quaternion.identity);

        Rigidbody rb = bullet.GetComponent<Rigidbody>();
        if (rb == null) {
            Debug.LogError("Bullet prefab must have a Rigidbody component!");
            Destroy(bullet);
            return;
        }

        // Direction from camera to target point
        Vector3 shootDirection = (targetPoint - transform.position).normalized;

        // Apply velocity
        rb.linearVelocity = shootDirection * bulletSpeed * Target.lossyScale.x;
    }

    Vector3 GetMouseWorldPoint() {
        Ray ray = cam.ScreenPointToRay(Input.mousePosition);

        // // Try to hit something in the scene
        // if (Physics.Raycast(ray, out RaycastHit hit, maxRayDistance))
        // {
        //     return hit.point;
        // }

        // If nothing hit, assume a point ~5 units in front of camera in the current view direction
        // This ensures center-mouse shoots roughly forward (slightly upward if camera tilted)
        return transform.position + ray.direction * 5f;
    }

    void UpdateCameraLook() {
        Vector3 mousePos = Input.mousePosition;

        // Convert mouse position to viewport point (-1 to 1 range, centered)
        Vector3 viewportPoint = cam.ScreenToViewportPoint(mousePos);
        Vector3 offset = viewportPoint - new Vector3(0.5f, 0.5f, 0.5f); // Center is (0.5, 0.5)
        offset.x *= -1;
        // Create desired direction from offset
        Vector3 desiredDirection = initialForward + new Vector3(offset.x, offset.y, 0f) * 2f; // Scale sensitivity

        // Clamp to max angle cone around initial forward
        Vector3 clampedDirection = Vector3.RotateTowards(initialForward, desiredDirection, maxTiltAngle * Mathf.Deg2Rad, 0f);

        // Instantly apply rotation (no smoothing)
        transform.rotation = Quaternion.LookRotation(clampedDirection);
    }
}