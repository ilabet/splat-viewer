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
            void Awake()
            {
                var field = GetComponent<InputField>();
                if (field != null) field.onEndEdit.AddListener(OnEndEdit);
            }

            void OnEndEdit(string _)
            {
                SplatViewer.Input.ViewerInput.Typing = false;
                var es = EventSystem.current;
                if (es != null && es.currentSelectedGameObject == gameObject)
                    es.SetSelectedGameObject(null);
            }

            public void OnSelect(BaseEventData _) => SplatViewer.Input.ViewerInput.Typing = true;
            public void OnDeselect(BaseEventData _) => SplatViewer.Input.ViewerInput.Typing = false;
            void OnDisable() => SplatViewer.Input.ViewerInput.Typing = false;
        }
    }
}
