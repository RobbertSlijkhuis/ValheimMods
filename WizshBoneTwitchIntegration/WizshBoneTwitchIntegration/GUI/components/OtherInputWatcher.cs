using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace WizshBoneTwitchIntegration.Gui
{
    /// <summary>
    /// Reports when the user presses or focuses a control (button, field, toggle, ...) outside this
    /// panel. Only watches while enabled and shown. Scrollbars don't count: they only change what is
    /// in view.
    /// </summary>
    internal class OtherInputWatcher : MonoBehaviour
    {
        private readonly List<RaycastResult> m_hits = new List<RaycastResult>();
        private Action m_onOtherInput;
        private GameObject m_openedFrom;
        private int m_openedFrame;

        public void Init(Action onOtherInput)
        {
            m_onOtherInput = onOtherInput;
        }

        private void OnEnable()
        {
            // The click that opened the panel must not close it again.
            m_openedFrom = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            m_openedFrame = Time.frameCount;
        }

        private void Update()
        {
            if (EventSystem.current == null || Time.frameCount == m_openedFrame)
                return;

            // The press is checked besides the focus, because toggles give up the focus right after a click
            // (see DeselectOnClick).
            GameObject focused = EventSystem.current.currentSelectedGameObject;
            bool focusMoved = focused != m_openedFrom && IsOtherInput(focused);

            if (focusMoved || (Input.GetMouseButtonDown(0) && IsOtherInput(ObjectUnderMouse())))
                m_onOtherInput?.Invoke();
        }

        private bool IsOtherInput(GameObject obj)
        {
            if (obj == null || obj.transform.IsChildOf(transform))
                return false;

            Selectable control = obj.GetComponentInParent<Selectable>();
            return control != null && control.IsInteractable() && !(control is Scrollbar);
        }

        private GameObject ObjectUnderMouse()
        {
            var pointer = new PointerEventData(EventSystem.current) { position = Input.mousePosition };
            EventSystem.current.RaycastAll(pointer, m_hits);
            return m_hits.Count > 0 ? m_hits[0].gameObject : null;
        }
    }
}
