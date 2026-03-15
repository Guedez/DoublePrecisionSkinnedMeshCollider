using System;
using UnityEngine;

public sealed class DestroyInTimeOrSoonAfterCollide : MonoBehaviour {
    public float ColTime = 2;
    public float StartTime = 10;

    public float T = 0;

    void Start() {
        T = StartTime;
    }

    void Update() {
        T -= Time.deltaTime;
        if (T <= 0) Destroy(gameObject);
    }

    private void OnCollisionEnter(Collision collision) {
        OnCollide();
    }

    public void OnCollide() {
        if (T > ColTime) {
            T = ColTime;
        }
    }
}