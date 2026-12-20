#if UNITY_6000_7_OR_NEWER
using System.Collections.Generic;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoMorePain.Editor
{
    internal static partial class HierarchyIconsManager
    {
        private static readonly Dictionary<HierarchyViewItem, ViewRow> ViewRows = new();
        private static HierarchyWindow _pointerWindow;
        private static HierarchyView _pointerView;
        private static Vector2 _pointerPosition;

        private static void RegisterHierarchyView()
        {
            HierarchyWindow.BindViewItem += BindViewRow;
            HierarchyWindow.UnbindViewItem += UnbindViewRow;
            HierarchyWindow.BindView += BindPreviewEvents;
            HierarchyWindow.UnbindView += UnbindPreviewEvents;
            EditorApplication.modifierKeysChanged += HandleModifierKeysChanged;
            EditorApplication.focusChanged += focused =>
            {
                if (!focused)
                    ForgetPreviewPointer();
            };
        }

        private static void BindPreviewEvents(HierarchyWindow window, HierarchyView view)
        {
            view.RegisterCallback<PointerMoveEvent, HierarchyWindow>(HandlePreviewPointerMove, window, TrickleDown.TrickleDown);
            view.RegisterCallback<PointerEnterEvent, HierarchyWindow>(HandlePreviewPointerEnter, window);
            view.RegisterCallback<PointerLeaveEvent>(HandlePreviewPointerLeave);
            window.rootVisualElement.RegisterCallback<KeyDownEvent>(HandleViewKeyDown, TrickleDown.TrickleDown);
            window.rootVisualElement.RegisterCallback<KeyUpEvent>(HandleViewKeyUp, TrickleDown.TrickleDown);
        }

        private static void UnbindPreviewEvents(HierarchyWindow window, HierarchyView view)
        {
            view.UnregisterCallback<PointerMoveEvent, HierarchyWindow>(HandlePreviewPointerMove, TrickleDown.TrickleDown);
            view.UnregisterCallback<PointerEnterEvent, HierarchyWindow>(HandlePreviewPointerEnter);
            view.UnregisterCallback<PointerLeaveEvent>(HandlePreviewPointerLeave);
            window.rootVisualElement.UnregisterCallback<KeyDownEvent>(HandleViewKeyDown, TrickleDown.TrickleDown);
            window.rootVisualElement.UnregisterCallback<KeyUpEvent>(HandleViewKeyUp, TrickleDown.TrickleDown);
            if (_pointerView == view)
                ForgetPreviewPointer();
        }

        private static void HandlePreviewPointerMove(PointerMoveEvent evt, HierarchyWindow window)
            => TrackPreviewPointer(window, (HierarchyView)evt.currentTarget, evt.position, evt.altKey, evt.target as VisualElement);

        private static void HandlePreviewPointerEnter(PointerEnterEvent evt, HierarchyWindow window)
            => TrackPreviewPointer(window, (HierarchyView)evt.currentTarget, evt.position, evt.altKey, null);

        private static void TrackPreviewPointer(HierarchyWindow window, HierarchyView view, Vector2 point, bool alt, VisualElement target)
        {
            _pointerWindow = window;
            _pointerView = view;
            _pointerPosition = point;
            UpdateHoveredPreview(alt, target);
        }

        private static void HandlePreviewPointerLeave(PointerLeaveEvent evt)
        {
            if (evt.target == _pointerView)
                ForgetPreviewPointer();
        }

        private static void ForgetPreviewPointer()
        {
            _pointerWindow = null;
            _pointerView = null;
            HierarchyHoverPreviewWindow.HideIfShown();
        }

        private static void UpdateHoveredPreview(bool alt, VisualElement target = null)
        {
            if (alt && _pointerWindow != null && NMPSettings.HierarchyHoverPreview)
            {
                target ??= _pointerView.panel?.Pick(_pointerPosition);
                for (var element = target; element != null && element != _pointerView; element = element.parent)
                {
                    var item = element as HierarchyViewItem;
                    if (item == null && element.ClassListContains(MultiColumnController.rowContainerUssClassName))
                        item = element.Q<HierarchyViewItem>();

                    if (item?.Handler is HierarchyGameObjectHandler handler)
                    {
                        var go = handler.GetGameObject(item.Node);
                        HierarchyHoverPreviewWindow.HandleHierarchyPointer(
                            go, _pointerWindow.position.position + _pointerPosition, _pointerWindow);
                        return;
                    }
                }
            }

            HierarchyHoverPreviewWindow.HideIfShown();
        }

        private static bool IsAltKey(KeyCode key) => key == KeyCode.LeftAlt || key == KeyCode.RightAlt;

        private static void HandleViewKeyDown(KeyDownEvent evt)
        {
            if (IsAltKey(evt.keyCode))
                UpdateHoveredPreview(true);
        }

        private static void HandleViewKeyUp(KeyUpEvent evt)
        {
            if (IsAltKey(evt.keyCode))
                UpdateHoveredPreview(evt.altKey);
        }

        private static void HandleModifierKeysChanged()
        {
            var evt = Event.current;
            if (evt != null && IsAltKey(evt.keyCode)
                && (evt.type == EventType.KeyDown || evt.type == EventType.KeyUp))
                UpdateHoveredPreview(evt.type == EventType.KeyDown || evt.alt);
        }

        private static void BindViewRow(HierarchyWindow window, HierarchyView view, HierarchyViewItem item)
        {
            UnbindViewRow(window, view, item);
            if (item.Handler is not HierarchyGameObjectHandler handler)
                return;

            var go = handler.GetGameObject(item.Node);
            if (go == null)
                return;

            var row = new ViewRow(window, view, item, go);
            ViewRows.Add(item, row);
            row.Refresh();
        }

        private static void UnbindViewRow(HierarchyWindow window, HierarchyView view, HierarchyViewItem item)
        {
            if (ViewRows.Remove(item, out var row))
                row.Unbind();
        }

        private static void RefreshViewRows()
        {
            foreach (var row in ViewRows.Values)
                row.Refresh();
        }

        private sealed class ViewRow
        {
            private const float ActiveToggleSlotWidth = 18f;
            private static readonly string FrozenCellClass = MultiColumnController.cellUssClassName + "--frozen";

            private readonly HierarchyWindow _window;
            private readonly HierarchyView _view;
            private readonly HierarchyViewItem _item;
            private readonly GameObject _go;
            private readonly StyleBackground _nativeIcon;
            private readonly StyleEnum<FontStyle> _nativeFont;
            private readonly StyleLength _nativePaddingLeft;
            private readonly Toggle _active;
            private readonly VisualElement _right;
            private readonly Label _tag;
            private readonly Label _layer;
            private readonly Button[] _buttons = new Button[MaxRightIcons];
            private readonly Image[] _images = new Image[MaxRightIcons];
            private readonly List<VisualElement> _frozenCells = new();

            private RightIcon[] _icons;
            private VisualElement _decorationHost;
            private Color _rowTint;
            private bool _folder;
            private bool _hovered;
            private Color _accent;

            internal ViewRow(HierarchyWindow window, HierarchyView view, HierarchyViewItem item, GameObject go)
            {
                _window = window;
                _view = view;
                _item = item;
                _go = go;
                _nativeIcon = item.Icon.style.backgroundImage;
                _nativeFont = item.Name.style.unityFontStyleAndWeight;
                _nativePaddingLeft = item.style.paddingLeft;

                UpdateDecorationHost();

                _active = new Toggle { name = "nmp-hierarchy-active", tooltip = "Toggle GameObject active" };
                _active.style.position = Position.Absolute;
                _active.style.left = 1f;
                _active.style.top = 2f;
                _active.style.width = ActiveToggleSlotWidth - 2f;
                _active.style.marginTop = _active.style.marginBottom = _active.style.marginLeft = _active.style.marginRight = 0;
                _active.RegisterValueChangedCallback(OnActiveChanged);
                item.Add(_active);

                _right = new VisualElement { name = "nmp-hierarchy-right", pickingMode = PickingMode.Ignore };
                _right.style.position = Position.Absolute;
                _right.style.right = 1;
                _right.style.top = _right.style.bottom = 0;
                _right.style.flexDirection = FlexDirection.Row;
                _right.style.alignItems = Align.Center;
                _tag = CreateBadge(Theme.TagBadge);
                _layer = CreateBadge(Theme.LayerBadge);
                _right.Add(_tag);
                _right.Add(_layer);
                for (int i = MaxRightIcons - 1; i >= 0; i--)
                    CreateComponentButton(i);
                item.Add(_right);

                item.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                item.Name.RegisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                item.RegisterCallback<PointerEnterEvent>(OnPointerEnter);
                item.RegisterCallback<PointerLeaveEvent>(OnPointerLeave);
                item.RegisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
            }

            internal void Refresh()
            {
                if (_go == null)
                    return;

                var globalId = GlobalObjectId.GetGlobalObjectIdSlow(_go).ToString();
                _folder = HierarchyFolderManager.IsFolder(globalId);
                var data = IconCache.GetOrBuild(_go.GetEntityId(), _go);
                var icon = (_folder ? IconCache.FolderIcon : data.Primary) as Texture2D;
                _item.Icon.style.backgroundImage = NMPSettings.HierarchyLeftIcon && icon != null
                    ? new StyleBackground(icon)
                    : _nativeIcon;

                _accent = Color.clear;
                bool highlighted = NMPSettings.HierarchyColors && HierarchyColorManager.TryGetColor(globalId, out _accent);
                _item.Name.style.unityFontStyleAndWeight = highlighted
                    ? new StyleEnum<FontStyle>(FontStyle.Bold)
                    : _nativeFont;
                _rowTint = highlighted
                    ? new Color(_accent.r, _accent.g, _accent.b, 0.30f)
                    : NMPSettings.HierarchyZebra && (_view.ViewModel.IndexOf(_item.Node) & 1) != 0
                        ? Theme.ZebraStripe
                        : Color.clear;
                RepaintDecoration();

                _active.SetValueWithoutNotify(_go.activeSelf);
                bool showActivation = NMPSettings.HierarchyActiveToggle;
                _item.style.paddingLeft = showActivation ? new StyleLength(ActiveToggleSlotWidth) : _nativePaddingLeft;
                _active.style.display = showActivation ? DisplayStyle.Flex : DisplayStyle.None;
                SetToggleVisibility();
                _icons = data.RightIcons;
                _tag.text = _go.CompareTag("Untagged") ? string.Empty : _go.tag;
                _layer.text = _go.layer == 0 ? string.Empty : LayerMask.LayerToName(_go.layer);
                _right.style.opacity = _go.activeInHierarchy ? 1 : InactiveAlpha;

                for (int i = 0; i < _icons.Length; i++)
                {
                    var entry = _icons[i];
                    _images[i].image = entry.Content.image;
                    _images[i].style.opacity = entry.Component == null || IsComponentEnabled(entry.Component)
                        ? 1 : DisabledAlpha;
                    _buttons[i].tooltip = entry.Content.tooltip;
                }

                ArrangeControls();
            }

            internal void Unbind()
            {
                _item.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                _item.Name.UnregisterCallback<GeometryChangedEvent>(OnGeometryChanged);
                _item.UnregisterCallback<PointerEnterEvent>(OnPointerEnter);
                _item.UnregisterCallback<PointerLeaveEvent>(OnPointerLeave);
                _item.UnregisterCallback<PointerDownEvent>(OnPointerDown, TrickleDown.TrickleDown);
                _item.Icon.style.backgroundImage = _nativeIcon;
                _item.Name.style.unityFontStyleAndWeight = _nativeFont;
                _item.style.paddingLeft = _nativePaddingLeft;
                RemoveDecoration();
                _right.RemoveFromHierarchy();
                _active.RemoveFromHierarchy();
            }

            private void ArrangeControls()
            {
                if (_icons == null)
                    return;

                float labelStart = _item.WorldToLocal(_item.Name.worldBound.position).x;
                float available = Mathf.Max(0f, _item.layout.width - labelStart - MinNameWidth);
                int count = !_folder && NMPSettings.HierarchyRightIcons
                    ? Mathf.Clamp(Mathf.FloorToInt(available / (IconSize + IconSpacing)), 0, _icons.Length)
                    : 0;
                for (int i = 0; i < MaxRightIcons; i++)
                    _buttons[i].style.display = i < count ? DisplayStyle.Flex : DisplayStyle.None;

                available -= count * (IconSize + IconSpacing);
                bool showBadges = !_folder && NMPSettings.HierarchyTagLayerBadges && available >= 52f;
                _tag.style.display = showBadges && _tag.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                _layer.style.display = showBadges && _layer.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }

            private static Label CreateBadge(Color color)
            {
                var label = new Label { pickingMode = PickingMode.Ignore };
                label.style.backgroundColor = color;
                label.style.fontSize = 9;
                label.style.paddingLeft = label.style.paddingRight = 3;
                label.style.marginRight = 3;
                return label;
            }

            private void CreateComponentButton(int index)
            {
                var button = new Button(() => OpenComponent(index)) { name = "nmp-hierarchy-component" };
                button.style.width = button.style.height = IconSize;
                button.style.flexShrink = 0;
                button.style.marginLeft = IconSpacing;
                button.style.marginTop = button.style.marginBottom = button.style.marginRight = 0;
                button.style.paddingLeft = button.style.paddingRight = button.style.paddingTop = button.style.paddingBottom = 0;
                button.style.borderLeftWidth = button.style.borderRightWidth = button.style.borderTopWidth = button.style.borderBottomWidth = 0;
                button.style.backgroundColor = Color.clear;
                button.RegisterCallback<PointerEnterEvent>(_ => button.style.backgroundColor = Theme.IconHover);
                button.RegisterCallback<PointerLeaveEvent>(_ => button.style.backgroundColor = Color.clear);
                var image = new Image { pickingMode = PickingMode.Ignore, scaleMode = ScaleMode.ScaleToFit };
                image.style.flexGrow = 1;
                button.Add(image);
                _right.Add(button);
                _buttons[index] = button;
                _images[index] = image;
            }

            private void OpenComponent(int index)
            {
                var component = _icons[index].Component;
                if (component != null)
                    ComponentQuickEditWindow.Open(component, _window.position.position + _buttons[index].worldBound.center);
            }

            private void UpdateDecorationHost()
            {
                var host = (VisualElement)_item;
                for (var ancestor = _item.parent; ancestor != null && ancestor != _view; ancestor = ancestor.parent)
                {
                    if (!ancestor.ClassListContains(MultiColumnController.rowContainerUssClassName))
                        continue;

                    host = ancestor;
                    break;
                }

                if (_decorationHost == host)
                    return;

                RemoveDecoration();
                _decorationHost = host;
                // Draw behind the columns without altering the virtualized row's children.
                host.generateVisualContent += DrawDecoration;
                foreach (var child in host.Children())
                {
                    if (!child.ClassListContains(FrozenCellClass))
                        continue;

                    // Frozen columns paint an opaque background over the row background.
                    child.generateVisualContent += DrawFrozenCellTint;
                    _frozenCells.Add(child);
                }
                RepaintDecoration();
            }

            private void RemoveDecoration()
            {
                if (_decorationHost == null)
                    return;

                _decorationHost.generateVisualContent -= DrawDecoration;
                foreach (var cell in _frozenCells)
                    cell.generateVisualContent -= DrawFrozenCellTint;
                RepaintDecoration();
                _frozenCells.Clear();
                _decorationHost = null;
            }

            private void RepaintDecoration()
            {
                _decorationHost.MarkDirtyRepaint();
                foreach (var cell in _frozenCells)
                    cell.MarkDirtyRepaint();
            }

            private static void FillDecoration(Painter2D painter, Rect rect, Color color)
            {
                painter.fillColor = color;
                painter.BeginPath();
                painter.MoveTo(rect.min);
                painter.LineTo(new Vector2(rect.xMax, rect.yMin));
                painter.LineTo(rect.max);
                painter.LineTo(new Vector2(rect.xMin, rect.yMax));
                painter.ClosePath();
                painter.Fill();
            }

            private void DrawFrozenCellTint(MeshGenerationContext context)
            {
                var cell = context.visualElement;
                if (_rowTint.a > 0 && cell.resolvedStyle.backgroundColor.a > 0)
                    FillDecoration(context.painter2D, new Rect(Vector2.zero, cell.layout.size), _rowTint);
            }

            private void DrawDecoration(MeshGenerationContext context)
            {
                if (_go == null)
                    return;

                var painter = context.painter2D;
                var rowRect = new Rect(Vector2.zero, _decorationHost.layout.size);
                if (_rowTint.a > 0f)
                    FillDecoration(painter, rowRect, _rowTint);

                if (_accent.a > 0)
                {
                    var stripe = new Rect(rowRect.x, rowRect.y, 4f, rowRect.height);
                    FillDecoration(painter, stripe, new Color(_accent.r, _accent.g, _accent.b, 1));
                }

                if (!NMPSettings.HierarchyTreeLines)
                    return;

                painter.strokeColor = Theme.TreeLine;
                painter.lineWidth = 1;
                float middle = rowRect.center.y;
                float x = _decorationHost.WorldToLocal(_item.Icon.worldBound.position).x - IndentWidth - 5;
                bool current = true;
                for (var node = _go.transform; node.parent != null; node = node.parent)
                {
                    bool last = node.GetSiblingIndex() == node.parent.childCount - 1;
                    if (current || !last)
                    {
                        painter.BeginPath();
                        painter.MoveTo(new Vector2(x, rowRect.yMin));
                        painter.LineTo(new Vector2(x, last ? middle : rowRect.yMax));
                        if (current)
                        {
                            painter.MoveTo(new Vector2(x, middle));
                            painter.LineTo(new Vector2(x + IndentWidth - 3, middle));
                        }
                        painter.Stroke();
                    }
                    current = false;
                    x -= IndentWidth;
                }
            }

            private void OnGeometryChanged(GeometryChangedEvent evt)
            {
                ArrangeControls();
                UpdateDecorationHost();
                RepaintDecoration();
            }

            private void OnActiveChanged(ChangeEvent<bool> evt)
            {
                if (_go == null)
                    return;

                SetObjectActive(_go, evt.newValue);
                Refresh();
            }

            private void SetToggleVisibility() =>
                _active.style.visibility = _hovered ? Visibility.Visible : Visibility.Hidden;

            private void OnPointerEnter(PointerEnterEvent evt)
            {
                _hovered = true;
                SetToggleVisibility();
            }

            private void OnPointerLeave(PointerLeaveEvent evt)
            {
                _hovered = false;
                SetToggleVisibility();
            }

            private void OnPointerDown(PointerDownEvent evt)
            {
                if (_go == null || !NMPSettings.HierarchyColors || !evt.altKey || evt.button != 0)
                    return;
                if (evt.target is VisualElement target && (_active.Contains(target) || _right.Contains(target)))
                    return;

                evt.StopImmediatePropagation();
                HierarchyColorPickerWindow.Open(new[] { _go }, _window.position.position + (Vector2)evt.position);
            }
        }
    }
}
#endif
