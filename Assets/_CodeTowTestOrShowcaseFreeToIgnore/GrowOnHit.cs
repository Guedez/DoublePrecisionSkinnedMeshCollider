using System;
using Unity.Mathematics;
using Unity.VisualScripting;
using UnityEngine;

[Serializable]
public struct ProportionModifierDescriptor {
    [Serializable]
    public struct BoneMod {
        public Transform bone;
        public Vector3 non_bone_translation;
        public Vector3 non_bone_rotation;
        public Vector3 object_scale;
        [HideInInspector] public Vector3 OriginalPosition;
        [HideInInspector] public Quaternion OriginalRotation;
        [HideInInspector] public Vector3 OriginalScale;
    }

    public BoneMod[] boneMods;
}

public sealed class GrowOnHit : MonoBehaviour {
    public GrowOnHit Retarget;
    public ProportionModifierDescriptor[] proportions;
    [HideInInspector] public float Size = 0;
    [HideInInspector] public float _Size = 0;

    public float add = 0.1f;
    public float mult = 1.01f;
    public float cap = float.PositiveInfinity;

    private void Start() {
        for (int i = 0; i < proportions.Length; i++) {
            ProportionModifierDescriptor Proportion = proportions[i];
            for (var index = 0; index < Proportion.boneMods.Length; index++) {
                ref ProportionModifierDescriptor.BoneMod T2 = ref Proportion.boneMods[index];
                T2.OriginalPosition = T2.bone.localPosition;
                T2.OriginalRotation = T2.bone.localRotation;
                T2.OriginalScale = T2.bone.localScale;
            }
        }
    }

    void Update() {
        // ReSharper disable once CompareOfFloatsByEqualityOperator
        if (_Size != Size) {
            _Size = Size;
            for (int i = 0; i < proportions.Length; i++) {
                float ProportionWeight = Size;
                ProportionModifierDescriptor Proportion = proportions[i];
                foreach (ProportionModifierDescriptor.BoneMod T2 in Proportion.boneMods) {
                    Transform fbt = T2.bone;
                    // Matrix4x4 result = Matrix4x4.TRS(Vector3.LerpUnclamped(Vector3.zero, T2.bone_translation, ProportionWeight), Quaternion.Euler(T2.bone_rotation),
                    //     Vector3.LerpUnclamped(Vector3.one, T2.bone_scale, ProportionWeight));
                    // Vector3 old;
                    if (T2.non_bone_rotation != Vector3.zero) {
                        fbt.localRotation = T2.OriginalRotation * Quaternion.Euler(Vector3.LerpUnclamped(Vector3.zero, T2.non_bone_rotation, ProportionWeight));
                    }
                    if (T2.non_bone_translation != Vector3.zero) {
                        fbt.localPosition = T2.OriginalPosition + Vector3.LerpUnclamped(Vector3.zero, T2.non_bone_translation, ProportionWeight);
                    }
                    fbt.localScale = T2.OriginalScale * math.pow(T2.object_scale, ProportionWeight);
                }
            }
        }
    }

    public void Grow() {
        if (Retarget != null) {
            Retarget.Grow();
        } else {
            Size += add;
            Size *= mult;
            if (Size > cap) Size = cap;
        }
    }
}