using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace VResQ.Control
{
    /// <summary>
    /// Fail-safe hold-to-drive UI button for VR ray-pointer and Desktop mouse D-Pad controls.
    /// Automatically invokes OnReleased (zero drive) on pointer up, pointer exit, disable, or focus loss
    /// so virtual drive input can never latch or stick.
    /// </summary>
    public class VResqHoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public float linearAxis;
        public float angularAxis;
        public bool IsHeld { get; private set; }

        public event Action<float, float> OnHeldChanged;
        public event Action OnReleased;

        public void OnPointerDown(PointerEventData eventData)
        {
            IsHeld = true;
            OnHeldChanged?.Invoke(linearAxis, angularAxis);
        }

        public void OnPointerUp(PointerEventData eventData) => Release();
        public void OnPointerExit(PointerEventData eventData) => Release();
        private void OnDisable() => Release();
        private void OnApplicationFocus(bool hasFocus) { if (!hasFocus) Release(); }

        public void Release()
        {
            if (!IsHeld) return;
            IsHeld = false;
            OnReleased?.Invoke();
        }
    }
}
