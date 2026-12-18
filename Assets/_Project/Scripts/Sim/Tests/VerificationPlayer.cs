#if UNITY_EDITOR || UNITY_ENABLE_CHECKS
using System;
using UnityEngine;

namespace Sim.Tests
{
    public sealed class VerificationPlayer : MonoBehaviour
    {
        private void Start()
        {
            try
            {
                DeterminismChecks.Verify();
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }
    }
}
#endif
