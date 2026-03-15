using Unity.Mathematics;
using UnityEngine;

/// <summary>
/// Applies a decaying sinusoidal "bounce" rotation effect to the GameObject.
/// The object oscillates around its initial rotation with amplitude and frequency
/// proportional to the current bounce value, which decreases over time.
/// </summary>
public sealed class BounceRotation : MonoBehaviour {
    public Transform Target;

    [Header("Bounce Settings")] [Tooltip("Initial bounce intensity (0 = no bounce)")] [Range(0f, 10f)]
    public float initialBounce = 0;

    [Tooltip("How much bounce decreases per second (as percentage of current value, e.g. 0.5 = 50% decay per second)")] [Range(0f, 5f)]
    public float decayRate = 1.5f;

    [Tooltip("Base oscillation frequency in Hz when bounce = 1")]
    public float baseFrequency = 4f;

    [Header("Axes to Affect")] public float XAmplitudePerUnitBounce = 15f;
    public float YAmplitudePerUnitBounce = 15f;
    public float ZAmplitudePerUnitBounce = 15f;

    // Internal state
    private Quaternion startingRotation;
    public float currentBounce;
    public float currentPhase;
    public float BouncePerHit;
    public float MaxBounce;

    private void Awake() {
        // Remember the initial local rotation
        Transform transform1 = Target != null ? Target : transform;
        startingRotation = transform1.localRotation;
        currentBounce = initialBounce;
    }

    private void Update() {
        if (currentBounce > 0f) {
            currentBounce -= currentBounce * decayRate * Time.deltaTime;

            if (currentBounce < 0.01f) {
                currentBounce = 0f;
            }
        }
        currentPhase += (0.25f + currentBounce) * Time.deltaTime;

        Transform transform1 = Target != null ? Target : transform;
        if (currentBounce <= 0f) {
            if (transform1.localRotation != startingRotation) {
                transform1.localRotation = startingRotation;
            }
            return;
        }

        Vector3 eulerOffset = Vector3.zero;

        float EBounce = math.min(1, currentBounce);

        eulerOffset.x = Mathf.Sin(currentPhase * baseFrequency * 2f * Mathf.PI) * EBounce * XAmplitudePerUnitBounce;
        eulerOffset.y = Mathf.Sin(currentPhase * baseFrequency * 2f * Mathf.PI + 0.3f) * EBounce * YAmplitudePerUnitBounce;
        eulerOffset.z = Mathf.Sin(currentPhase * baseFrequency * 2f * Mathf.PI + 0.6f) * EBounce * ZAmplitudePerUnitBounce;

        Quaternion offsetRotation = Quaternion.Euler(eulerOffset);
        transform1.localRotation = startingRotation * offsetRotation;
    }

    public Transform GirlSizeDivider;
    public GrowOnHit GrowHitDivider;

    public void DoBounce() {
        float div1 = math.pow(GirlSizeDivider.localScale.x, 0.1f);
        float div2 = math.pow(1 + GrowHitDivider.Size, 0.5f);
        currentBounce = math.min(MaxBounce, currentBounce + BouncePerHit / (div1 * div2));
    }
}