using System;
using System.Runtime.InteropServices;
using Game.Input;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace Noodle.Mod
{
    internal readonly struct ShortcutModifiers
    {
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        internal readonly bool SystemHeld, Control, RemappedControl;

        // Unity can identify the physical Command key as Meta even when
        // Windows maps it to Ctrl. Always give actual Windows chords priority.
        internal ShortcutModifiers(bool ctrl, bool meta, bool windowsCtrl, bool windowsKey)
        {
            SystemHeld = windowsKey || (meta && !windowsCtrl);
            Control = !SystemHeld && windowsCtrl;
            RemappedControl = Control && !ctrl;
        }

        internal static ShortcutModifiers Current
        {
            get
            {
                var keys = Keyboard.current;
                bool ctrl = keys?.ctrlKey.isPressed == true;
                bool meta = keys != null && (keys.leftMetaKey.isPressed || keys.rightMetaKey.isPressed);
                if (Application.platform != RuntimePlatform.WindowsPlayer || !Application.isFocused)
                    return new ShortcutModifiers(ctrl, meta, ctrl, meta);
                return new ShortcutModifiers(ctrl, meta, GetAsyncKeyState(0x11) < 0,
                    GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0);
            }
        }

        // Only supplement the game's action when Unity missed the logical Ctrl.
        // Follow the player's current binding, including any extra modifiers.
        internal bool Pressed(Keyboard keys, ProxyBinding binding)
        {
            if (!RemappedControl || keys == null || !binding.isSet) return false;
            var key = InputControlPath.TryFindControl<KeyControl>(keys, binding.path);
            return key != null && key.wasPressedThisFrame && Matches(keys, binding, true);
        }

        internal static bool Matches(Keyboard keys, ProxyBinding binding, bool control)
        {
            if (keys == null || !binding.isSet) return false;
            bool ctrl = false, shift = false, alt = false;
            foreach (var modifier in binding.modifiers)
            {
                string path = modifier.m_Path;
                if (string.IsNullOrEmpty(path)) continue;
                if (path.EndsWith("/ctrl", StringComparison.OrdinalIgnoreCase)) ctrl = true;
                else if (path.EndsWith("/shift", StringComparison.OrdinalIgnoreCase)) shift = true;
                else if (path.EndsWith("/alt", StringComparison.OrdinalIgnoreCase)) alt = true;
                else return false;
            }
            return ctrl == control && keys.shiftKey.isPressed == shift && keys.altKey.isPressed == alt;
        }
    }
}
