using UnityEngine;
#if !ENABLE_LEGACY_INPUT_MANAGER && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using IKey = UnityEngine.InputSystem.Key;
#endif

/// <summary>
/// Keyboard and mouse access that works with either the old Input Manager or the new
/// Input System package (Unity 6 projects default to the new one).
/// </summary>
public static class InputCompat
{
    /// <summary>Digit key 1-9 on the main row OR the number pad.</summary>
    public static bool DigitDown(int d)
    {
        return KeyDown(KeyCode.Alpha0 + d) || KeyDown(KeyCode.Keypad0 + d);
    }

    public static bool KeyDown(KeyCode k)
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKeyDown(k);
#elif ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return false;
        IKey key = Map(k);
        return key != IKey.None && kb[key].wasPressedThisFrame;
#else
        return false;
#endif
    }

    public static bool KeyHeld(KeyCode k)
    {
#if ENABLE_LEGACY_INPUT_MANAGER
        return Input.GetKey(k);
#elif ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb == null) return false;
        IKey key = Map(k);
        return key != IKey.None && kb[key].isPressed;
#else
        return false;
#endif
    }

    public static Vector2 MousePosition
    {
        get
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            return Input.mousePosition;
#elif ENABLE_INPUT_SYSTEM
            var m = Mouse.current;
            return m != null ? m.position.ReadValue() : Vector2.zero;
#else
            return Vector2.zero;
#endif
        }
    }

#if !ENABLE_LEGACY_INPUT_MANAGER && ENABLE_INPUT_SYSTEM
    static IKey Map(KeyCode k)
    {
        // every letter and digit key (main row + number pad) works, not only a fixed list
        if (k >= KeyCode.A && k <= KeyCode.Z) return IKey.A + (k - KeyCode.A);
        if (k >= KeyCode.Alpha1 && k <= KeyCode.Alpha9) return IKey.Digit1 + (k - KeyCode.Alpha1);
        if (k == KeyCode.Alpha0) return IKey.Digit0;
        if (k >= KeyCode.Keypad0 && k <= KeyCode.Keypad9) return IKey.Numpad0 + (k - KeyCode.Keypad0);
        switch (k)
        {
            case KeyCode.Space: return IKey.Space;
            case KeyCode.Return: return IKey.Enter;
            case KeyCode.KeypadEnter: return IKey.NumpadEnter;
            case KeyCode.Escape: return IKey.Escape;
            case KeyCode.LeftShift: return IKey.LeftShift;
            case KeyCode.F12: return IKey.F12;
            default: return IKey.None;
        }
    }
#endif
}
