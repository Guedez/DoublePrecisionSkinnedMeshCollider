using UnityEngine;

public class OrganicSmoothMover : MonoBehaviour {
    public Vector3 targetPosition;
    public float moveSpeed = 5f;
    public float maxDistance = 10f;

    private void Update() {
        Vector3 desiredPosition = Vector3.MoveTowards(
            transform.position,
            targetPosition,
            moveSpeed * Time.deltaTime
        );

        transform.position = GetClampedPosition(desiredPosition);
    }

    private Vector3 GetClampedPosition(Vector3 position) {
        Vector3 fromCenter = position - targetPosition;

        if (fromCenter.sqrMagnitude > maxDistance * maxDistance) {
            return targetPosition + fromCenter.normalized * maxDistance;
        }

        return position;
    }
}