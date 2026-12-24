using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace YARG.Menu.Navigation
{
    public sealed class NavigatableButton : NavigatableBehaviour
#if UNITY_IOS || YARG_MOBILE_UI
        , IPointerClickHandler
#endif
    {
        [SerializeField]
        private Button.ButtonClickedEvent _onClick = new();

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
#if !(UNITY_IOS || YARG_MOBILE_UI)
            Confirm();
#endif
        }

#if UNITY_IOS || YARG_MOBILE_UI
        // iOS port: a touch confirms when the finger lifts, and not at all if it turned into a
        // drag, so scrolling a menu by dragging across buttons never presses them.
        public void OnPointerClick(PointerEventData eventData)
        {
            Confirm();
        }
#endif

        public override void Confirm()
        {
            _onClick.Invoke();
        }

        public void RemoveOnClickListeners()
        {
            _onClick.RemoveAllListeners();
        }

        /// <summary>
        /// Also drops what the button was set up to do in the editor, which
        /// <see cref="SetOnClickEvent"/> keeps.
        /// </summary>
        public void ReplaceOnClickEvent(UnityAction a)
        {
            _onClick = new Button.ButtonClickedEvent();
            _onClick.AddListener(a);
        }

        public void SetOnClickEvent(UnityAction a)
        {
            _onClick.RemoveAllListeners();
            _onClick.AddListener(a);
        }
    }
}