using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace SplatViewer.UI
{
    public static class PhoneInput
    {
        public static InputField Prepare(
            InputField field,
            TouchScreenKeyboardType keyboard = TouchScreenKeyboardType.Default,
            InputField.ContentType content = InputField.ContentType.Standard)
        {
            if (field == null) return null;
            field.keyboardType = keyboard;
            field.contentType = content;
            field.shouldHideMobileInput = false;
            if (field.GetComponent<TypingTracker>() == null)
                field.gameObject.AddComponent<TypingTracker>();
            return field;
        }

        sealed class TypingTracker : MonoBehaviour, ISelectHandler, IDeselectHandler
        {
            public void OnSelect(BaseEventData _) => SplatViewer.Input.ViewerInput.Typing = true;
            public void OnDeselect(BaseEventData _) => SplatViewer.Input.ViewerInput.Typing = false;
            void OnDisable() => SplatViewer.Input.ViewerInput.Typing = false;
        }
    }
}
