using UnityEngine;

[ExecuteInEditMode]
public class TwoBoneIK : MonoBehaviour
{
    // Bone transforms (local-space references)
    public Transform Upper;   // e.g., thigh or upper leg
    public Transform Lower;   // e.g., shin or lower leg
    public Transform End;     // e.g., foot (end effector)

    // Target & pole (knee target)
    public Transform Target;  // desired foot position
    public Transform Pole;    // direction the knee should bend toward

    // Optional rotation offsets (tweak in the Inspector)
    public float UpperRotationOffset;
    public float LowerRotationOffset;

    // Helper variables
    private float a;          // length of upper bone
    private float b;          // length of lower bone
    private float c;          // distance hip-to-target
    private Vector3 en;       // normal of the plane formed by hip, target and pole

    void Update()
    {
        // ----- lengths & plane normal -----
        a = Lower.localPosition.magnitude;
        b = End.localPosition.magnitude;
        c = Vector3.Distance(Upper.position, Target.position);
        en = Vector3.Cross(Target.position - Upper.position, Pole.position - Upper.position);

        // ----- rotate upper bone to point at target -----
        // 1. Look toward target, using the pole-derived normal
        Upper.rotation = Quaternion.LookRotation(
            Target.position - Upper.position,
            Quaternion.AngleAxis(UpperRotationOffset, Lower.position - Upper.position) * en);

        // 2. Apply the bend angle computed with the cosine rule
        Upper.rotation *= Quaternion.Inverse(
            Quaternion.FromToRotation(Vector3.forward, Lower.localPosition));
        Upper.rotation = Quaternion.AngleAxis(-CosAngle(a, c, b), -en) * Upper.rotation;

        // ----- rotate lower bone to point at target -----
        Lower.rotation = Quaternion.LookRotation(
            Target.position - Lower.position,
            Quaternion.AngleAxis(LowerRotationOffset, End.position - Lower.position) * en);
        Lower.rotation *= Quaternion.Inverse(
            Quaternion.FromToRotation(Vector3.forward, End.localPosition));
    }

    // Cosine rule helper – returns the angle (in degrees) between the two bone segments
    private float CosAngle(float a, float b, float c)
    {
        float cos = (-c * c + a * a + b * b) / (2 * a * b);
        if (float.IsNaN(Mathf.Acos(cos) * Mathf.Rad2Deg))
            return 1f; // fallback when the triangle is degenerate
        return Mathf.Acos(cos) * Mathf.Rad2Deg;
    }
}