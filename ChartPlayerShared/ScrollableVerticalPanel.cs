using System;
using UILayout;

namespace ChartPlayer
{
    public sealed class ScrollableVerticalPanel : HorizontalStack, IScrollable
    {
        sealed class ScrollViewport : Dock
        {
            public UIElement Content { get; }
            public float MaxHeight { get; set; }
            public float ScrollOffset { get; set; }
            public float ContentHeight { get; private set; }
            public float ViewportHeight { get; private set; }
            public Action OnLayoutChanged { get; set; }

            public ScrollViewport(UIElement content, float maxHeight)
            {
                Content = content;
                MaxHeight = maxHeight;
                ClipToBounds = true;
                HorizontalAlignment = EHorizontalAlignment.Stretch;
                VerticalAlignment = EVerticalAlignment.Stretch;
                Children.Add(content);
            }

            protected override void GetContentSize(out float width, out float height)
            {
                Content.GetSize(out float contentWidth, out float contentHeight);
                ContentHeight = contentHeight;
                width = contentWidth;
                height = Math.Min(contentHeight, MaxHeight);
            }

            public override void UpdateContentLayout()
            {
                Content.GetSize(out _, out float contentHeight);
                ContentHeight = contentHeight;
                ViewportHeight = Math.Max(0.0f, ContentBounds.Height);

                float maxScroll = Math.Max(0.0f, ContentHeight - ViewportHeight);
                ScrollOffset = Math.Clamp(ScrollOffset, 0.0f, maxScroll);

                float contentDrawHeight = Math.Max(ContentHeight, ViewportHeight);
                RectF childBounds = new RectF(
                    ContentBounds.Left,
                    ContentBounds.Top - ScrollOffset,
                    ContentBounds.Width,
                    contentDrawHeight);
                Content.SetBounds(in childBounds, this);

                OnLayoutChanged?.Invoke();
            }
        }

        readonly ScrollViewport viewport;
        readonly VerticalScrollBarWithArrows scrollBar;
        const float ScrollStep = 40.0f;

        public ScrollableVerticalPanel(UIElement content, float maxHeight)
        {
            HorizontalAlignment = EHorizontalAlignment.Stretch;
            VerticalAlignment = EVerticalAlignment.Stretch;
            ChildSpacing = 6;

            viewport = new ScrollViewport(content, maxHeight);
            Children.Add(viewport);

            scrollBar = new VerticalScrollBarWithArrows
            {
                VerticalAlignment = EVerticalAlignment.Stretch,
                Visible = false
            };
            scrollBar.ScrollBar.Scrollable = this;
            Children.Add(scrollBar);

            viewport.OnLayoutChanged = SyncScrollBar;
        }

        void SyncScrollBar()
        {
            float contentHeight = viewport.ContentHeight;
            float viewportHeight = viewport.ViewportHeight;
            bool needsScroll = (viewportHeight > 0.0f) && (contentHeight > viewportHeight + 1.0f);

            scrollBar.Visible = needsScroll;
            if (!needsScroll)
            {
                scrollBar.ScrollBar.SetVisiblePercent(1.0f);
                scrollBar.ScrollBar.SetScrollPercent(0.0f);
                return;
            }

            float maxScroll = Math.Max(1.0f, contentHeight - viewportHeight);
            scrollBar.ScrollBar.SetVisiblePercent(Math.Clamp(viewportHeight / contentHeight, 0.05f, 1.0f));
            scrollBar.ScrollBar.SetScrollPercent(Math.Clamp(viewport.ScrollOffset / maxScroll, 0.0f, 1.0f));
        }

        void SetScrollOffset(float offset)
        {
            float maxScroll = Math.Max(0.0f, viewport.ContentHeight - viewport.ViewportHeight);
            viewport.ScrollOffset = Math.Clamp(offset, 0.0f, maxScroll);
            viewport.UpdateContentLayout();
        }

        public override bool HandleMouseWheel(int delta)
        {
            if (viewport.ContentHeight > viewport.ViewportHeight + 1.0f)
            {
                SetScrollOffset(viewport.ScrollOffset - (delta > 0 ? ScrollStep : -ScrollStep));
                return true;
            }

            return base.HandleMouseWheel(delta);
        }

        public void ScrollBackward()
        {
            SetScrollOffset(viewport.ScrollOffset - ScrollStep);
        }

        public void ScrollForward()
        {
            SetScrollOffset(viewport.ScrollOffset + ScrollStep);
        }

        public void ScrollPageBackward()
        {
            SetScrollOffset(viewport.ScrollOffset - Math.Max(ScrollStep, viewport.ViewportHeight * 0.85f));
        }

        public void ScrollPageForward()
        {
            SetScrollOffset(viewport.ScrollOffset + Math.Max(ScrollStep, viewport.ViewportHeight * 0.85f));
        }

        public void SetScrollPercent(float scrollPercent)
        {
            float maxScroll = Math.Max(0.0f, viewport.ContentHeight - viewport.ViewportHeight);
            SetScrollOffset(Math.Clamp(scrollPercent, 0.0f, 1.0f) * maxScroll);
        }
    }
}
