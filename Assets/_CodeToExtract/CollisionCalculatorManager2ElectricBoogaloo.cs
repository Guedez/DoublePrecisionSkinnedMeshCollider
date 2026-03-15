using System;
using UnityEngine;

public sealed class CollisionCalculatorManager2ElectricBoogaloo : MonoBehaviour
{
    private void LateUpdate() {
        if (CollisionCalculatorManager.FixedUpdateRan) {
            CollisionCalculatorManager.CollectAndProcess();
        }
    }
}
