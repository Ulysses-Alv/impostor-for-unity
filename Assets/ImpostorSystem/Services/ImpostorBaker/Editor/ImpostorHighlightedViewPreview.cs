using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace ImpostorPlugin.Editor
{
    internal sealed class ImpostorHighlightedViewPreview : IDisposable
    {
        private readonly Foldout _panel;
        private readonly Image _image;
        private readonly Label _caption;
        private readonly HelpBox _issue;
        private Texture2D _texture;
        private ImpostorPreviewInputs _inputs;
        private int _viewIndex;

        internal ImpostorHighlightedViewPreview(Foldout panel)
        {
            _panel = panel;
            _image = panel.Q<Image>("highlighted-view-image");
            _image.scaleMode = ScaleMode.ScaleToFit;
            _caption = panel.Q<Label>("highlighted-view-caption");
            _issue = panel.Q<HelpBox>("highlighted-view-issue");
            Clear();
        }

        internal bool Expanded => _panel.value;

        internal void Refresh(GameObject source, ImpostorData data, IReadOnlyList<BakeMesh> meshes, int index, string issue)
        {
            if (!Expanded) return;
            if (data == null || !string.IsNullOrEmpty(issue))
            {
                Clear();
                _caption.text = "Select a valid source in Edit Mode to preview a capture.";
                ShowIssue(issue);
                return;
            }

            if (_texture != null && _viewIndex == index && _inputs.Matches(source, data, meshes)) return;
            Clear();
            try
            {
                var inputs = new ImpostorPreviewInputs(source, data, meshes);
                _texture = ImpostorBakeOrchestrator.PreviewCaptureView(data, meshes, index);
                _inputs = inputs;
                _viewIndex = index;
                _image.image = _texture;
                _image.style.display = DisplayStyle.Flex;
                _caption.text = $"View {index + 1} of {data.Snapshots.Length} · {_texture.width} × {_texture.height} px · Captured albedo and coverage";
            }
            catch (Exception error)
            {
                Clear();
                _caption.text = "This capture could not be previewed.";
                ShowIssue(error.Message);
            }
        }

        internal bool InvalidateReimportedAssets()
        {
            if (_inputs?.AssetsReimported() != true) return false;
            Clear();
            return true;
        }

        internal void Clear()
        {
            _image.image = null;
            _image.style.display = DisplayStyle.None;
            if (_texture != null) Object.DestroyImmediate(_texture);
            _texture = null;
            _inputs = null;
            _caption.text = string.Empty;
            ShowIssue(null);
        }

        private void ShowIssue(string message)
        {
            _issue.text = message ?? string.Empty;
            _issue.messageType = HelpBoxMessageType.Error;
            _issue.style.display = string.IsNullOrEmpty(message) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        public void Dispose() => Clear();
    }
}
