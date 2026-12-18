using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace OCP
{
    // Single gateway from the legacy Input Manager to the Input System
    // package. Keeps the existing Update polling shape (pressed this frame /
    // held / released this frame, pointer position, pointer delta, wheel) so
    // gameplay scripts only swap the backend. Reads are null-safe: with no
    // keyboard or mouse attached (headless batch mode) every query returns
    // its neutral value. KeyCode fields stay inspector-tunable; codes with
    // no mapping below (keypad, Alt, command keys) read as unpressed.
    // Mouse deltas and wheel keep the legacy feel: the old Mouse X/Y/Scroll
    // axes carried sensitivity 0.1 (see InputManager.asset). Wheel units
    // are banked into whole 120-unit notches before the 0.1 gain, matching
    // the legacy per-notch value on standard and high-res wheels alike.
    public static class RtsInput
    {
        const float LegacyMouseSensitivity = 0.1f;
        const float WheelUnitsPerNotch = 120f;

        public static bool KeyDown(KeyCode key)
        {
            var button = KeyButton(key);
            return button != null && button.wasPressedThisFrame;
        }

        public static bool KeyHeld(KeyCode key)
        {
            var button = KeyButton(key);
            return button != null && button.isPressed;
        }

        public static bool KeyUp(KeyCode key)
        {
            var button = KeyButton(key);
            return button != null && button.wasReleasedThisFrame;
        }

        public static bool EitherHeld(KeyCode a, KeyCode b) => KeyHeld(a) || KeyHeld(b);

        public static bool MouseDown(int button)
        {
            var control = MouseButton(button);
            return control != null && control.wasPressedThisFrame;
        }

        public static bool MouseHeld(int button)
        {
            var control = MouseButton(button);
            return control != null && control.isPressed;
        }

        public static bool MouseUp(int button)
        {
            var control = MouseButton(button);
            return control != null && control.wasReleasedThisFrame;
        }

        public static Vector3 MousePosition
        {
            get
            {
                var mouse = Mouse.current;
                return mouse == null ? Vector3.zero : (Vector3)mouse.position.ReadValue();
            }
        }

        public static Vector2 MouseDelta
        {
            get
            {
                var mouse = Mouse.current;
                return mouse == null ? Vector2.zero : mouse.delta.ReadValue() * LegacyMouseSensitivity;
            }
        }

        // High-resolution wheels report fractions of a notch per frame
        // while legacy counted whole notches, so bank partial units here
        // and only emit full 120-unit detents (the signed remainder
        // carries over). A fresh sub-notch tick after idle still counts
        // as one legacy notch so small-unit wheels zoom per click, while
        // continuous streams stay proportional. Cached per frame so
        // multiple camera readers share one banking pass.
        static float scrollBank;
        static float lastScrollRaw;
        static int scrollBankFrame = -1;
        static float scrollTick;

        public static float MouseScroll
        {
            get
            {
                if (Time.frameCount == scrollBankFrame)
                    return scrollTick;
                scrollBankFrame = Time.frameCount;
                var mouse = Mouse.current;
                var raw = mouse == null ? 0f : mouse.scroll.ReadValue().y;
                scrollBank += raw;
                var notches = (int)(scrollBank / WheelUnitsPerNotch);
                if (notches != 0)
                    scrollBank -= notches * WheelUnitsPerNotch;
                else if (Mathf.Abs(raw) >= 1f && lastScrollRaw == 0f)
                    notches = raw > 0f ? 1 : -1;
                lastScrollRaw = raw;
                scrollTick = notches * LegacyMouseSensitivity;
                return scrollTick;
            }
        }

        static ButtonControl MouseButton(int button)
        {
            var mouse = Mouse.current;
            if (mouse == null)
                return null;
            switch (button)
            {
                case 0: return mouse.leftButton;
                case 1: return mouse.rightButton;
                case 2: return mouse.middleButton;
                default: return null;
            }
        }

        static KeyControl KeyButton(KeyCode key)
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
                return null;
            switch (key)
            {
                case KeyCode.A: return keyboard.aKey;
                case KeyCode.B: return keyboard.bKey;
                case KeyCode.C: return keyboard.cKey;
                case KeyCode.D: return keyboard.dKey;
                case KeyCode.E: return keyboard.eKey;
                case KeyCode.F: return keyboard.fKey;
                case KeyCode.G: return keyboard.gKey;
                case KeyCode.H: return keyboard.hKey;
                case KeyCode.I: return keyboard.iKey;
                case KeyCode.J: return keyboard.jKey;
                case KeyCode.K: return keyboard.kKey;
                case KeyCode.L: return keyboard.lKey;
                case KeyCode.M: return keyboard.mKey;
                case KeyCode.N: return keyboard.nKey;
                case KeyCode.O: return keyboard.oKey;
                case KeyCode.P: return keyboard.pKey;
                case KeyCode.Q: return keyboard.qKey;
                case KeyCode.R: return keyboard.rKey;
                case KeyCode.S: return keyboard.sKey;
                case KeyCode.T: return keyboard.tKey;
                case KeyCode.U: return keyboard.uKey;
                case KeyCode.V: return keyboard.vKey;
                case KeyCode.W: return keyboard.wKey;
                case KeyCode.X: return keyboard.xKey;
                case KeyCode.Y: return keyboard.yKey;
                case KeyCode.Z: return keyboard.zKey;
                case KeyCode.Alpha0: return keyboard.digit0Key;
                case KeyCode.Alpha1: return keyboard.digit1Key;
                case KeyCode.Alpha2: return keyboard.digit2Key;
                case KeyCode.Alpha3: return keyboard.digit3Key;
                case KeyCode.Alpha4: return keyboard.digit4Key;
                case KeyCode.Alpha5: return keyboard.digit5Key;
                case KeyCode.Alpha6: return keyboard.digit6Key;
                case KeyCode.Alpha7: return keyboard.digit7Key;
                case KeyCode.Alpha8: return keyboard.digit8Key;
                case KeyCode.Alpha9: return keyboard.digit9Key;
                case KeyCode.F1: return keyboard.f1Key;
                case KeyCode.F2: return keyboard.f2Key;
                case KeyCode.F3: return keyboard.f3Key;
                case KeyCode.F4: return keyboard.f4Key;
                case KeyCode.F5: return keyboard.f5Key;
                case KeyCode.F6: return keyboard.f6Key;
                case KeyCode.F7: return keyboard.f7Key;
                case KeyCode.F8: return keyboard.f8Key;
                case KeyCode.F9: return keyboard.f9Key;
                case KeyCode.F10: return keyboard.f10Key;
                case KeyCode.F11: return keyboard.f11Key;
                case KeyCode.F12: return keyboard.f12Key;
                case KeyCode.UpArrow: return keyboard.upArrowKey;
                case KeyCode.DownArrow: return keyboard.downArrowKey;
                case KeyCode.LeftArrow: return keyboard.leftArrowKey;
                case KeyCode.RightArrow: return keyboard.rightArrowKey;
                case KeyCode.LeftShift: return keyboard.leftShiftKey;
                case KeyCode.RightShift: return keyboard.rightShiftKey;
                case KeyCode.LeftControl: return keyboard.leftCtrlKey;
                case KeyCode.RightControl: return keyboard.rightCtrlKey;
                case KeyCode.Escape: return keyboard.escapeKey;
                case KeyCode.Delete: return keyboard.deleteKey;
                case KeyCode.Quote: return keyboard.quoteKey;
                case KeyCode.Space: return keyboard.spaceKey;
                case KeyCode.Return: return keyboard.enterKey;
                case KeyCode.Tab: return keyboard.tabKey;
                case KeyCode.Backspace: return keyboard.backspaceKey;
                default: return null;
            }
        }
    }
}
