using System;
using NOVR.MotionControls;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

namespace NOVR.VrUi;

// Opens Steam's built-in VR overlay keyboard when a motion-controller user
// focuses a UGUI InputField or TMP_InputField (multiplayer passwords, lobby
// names, workshop/server search, chat). Physical mouse/keyboard focus is left
// untouched whenever the desktop mouse owns the pointer.
internal sealed class VrSteamKeyboard : NOVRBehaviour
{
    private Callback<GamepadTextInputDismissed_t>? _dismissedCallback;
    private GameObject? _lastSelected;
    private GameObject? _activeTarget;
    private InputField? _activeLegacy;
    private TMP_InputField? _activeTmp;
    private bool _open;

    private void Update()
    {
        var system = EventSystem.current;
        var selected = system != null ? system.currentSelectedGameObject : null;
        if (selected == null)
        {
            _lastSelected = null;
            return;
        }

        var cursor = VrUiCursor.I;
        var reclicked = selected == _lastSelected && cursor?.IsControllerPointer == true && cursor.PrimaryPressed;
        if (selected == _lastSelected && !reclicked)
            return;
        _lastSelected = selected;

        if (_open || !XRSettings.enabled || !TrackedControllers.Available || (cursor != null && !cursor.IsControllerPointer))
            return;

        if (selected.TryGetComponent<InputField>(out var legacy) &&
            legacy.isActiveAndEnabled && legacy.IsInteractable() && !legacy.readOnly)
        {
            var password = legacy.contentType == InputField.ContentType.Password ||
                           legacy.inputType == InputField.InputType.Password;
            var limit = legacy.characterLimit > 0 ? (uint)legacy.characterLimit : 256u;
            var description = DescribePlaceholder(legacy.placeholder, selected.name);
            if (TryShowOverlayKeyboard(password, legacy.multiLine, description, limit, legacy.text ?? string.Empty))
            {
                _open = true;
                _activeTarget = selected;
                _activeLegacy = legacy;
                _activeTmp = null;
            }
            return;
        }

        if (selected.TryGetComponent<TMP_InputField>(out var tmp) &&
            tmp.isActiveAndEnabled && tmp.IsInteractable() && !tmp.readOnly)
        {
            var password = tmp.contentType == TMP_InputField.ContentType.Password ||
                           tmp.inputType == TMP_InputField.InputType.Password;
            var limit = tmp.characterLimit > 0 ? (uint)tmp.characterLimit : 256u;
            var description = DescribePlaceholder(tmp.placeholder, selected.name);
            if (TryShowOverlayKeyboard(password, tmp.multiLine, description, limit, tmp.text ?? string.Empty))
            {
                _open = true;
                _activeTarget = selected;
                _activeLegacy = null;
                _activeTmp = tmp;
            }
        }
    }

    private bool TryShowOverlayKeyboard(bool password, bool multiLine, string description, uint maxChars, string existing)
    {
        try
        {
            _dismissedCallback ??= Callback<GamepadTextInputDismissed_t>.Create(OnKeyboardDismissed);
            var mode = password
                ? EGamepadTextInputMode.k_EGamepadTextInputModePassword
                : EGamepadTextInputMode.k_EGamepadTextInputModeNormal;
            var lineMode = multiLine
                ? EGamepadTextInputLineMode.k_EGamepadTextInputLineModeMultipleLines
                : EGamepadTextInputLineMode.k_EGamepadTextInputLineModeSingleLine;
            return SteamUtils.ShowGamepadTextInput(mode, lineMode, description, maxChars, existing);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void OnKeyboardDismissed(GamepadTextInputDismissed_t result)
    {
        var target = _activeTarget;
        var legacy = _activeLegacy;
        var tmp = _activeTmp;
        _open = false;
        _activeTarget = null;
        _activeLegacy = null;
        _activeTmp = null;

        if (result.m_bSubmitted)
        {
            var text = string.Empty;
            try
            {
                var length = SteamUtils.GetEnteredGamepadTextLength();
                if (length > 0 && SteamUtils.GetEnteredGamepadTextInput(out var entered, length) && entered != null)
                    text = entered;
            }
            catch (Exception)
            {
                return;
            }

            if (legacy != null && legacy.gameObject.activeInHierarchy)
            {
                legacy.text = text;
                legacy.onEndEdit?.Invoke(text);
            }
            else if (tmp != null && tmp.gameObject.activeInHierarchy)
            {
                tmp.text = text;
                tmp.onEndEdit?.Invoke(text);
                tmp.onSubmit?.Invoke(text);
            }
        }

        var system = EventSystem.current;
        if (system != null && system.currentSelectedGameObject == target)
        {
            _lastSelected = null;
            system.SetSelectedGameObject(null);
        }
    }

    private static string DescribePlaceholder(Graphic? placeholder, string fallback)
    {
        if (placeholder is Text uiText && !string.IsNullOrWhiteSpace(uiText.text))
            return uiText.text.Trim();
        if (placeholder is TMP_Text tmpText && !string.IsNullOrWhiteSpace(tmpText.text))
            return tmpText.text.Trim();
        return string.IsNullOrWhiteSpace(fallback) ? "Enter text" : fallback;
    }

    private void OnDestroy()
    {
        _dismissedCallback?.Dispose();
        _dismissedCallback = null;
        _open = false;
        _activeTarget = null;
        _activeLegacy = null;
        _activeTmp = null;
    }
}
