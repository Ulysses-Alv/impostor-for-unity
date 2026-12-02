using System;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ImpostorPlugin.Editor
{
    internal sealed class ImpostorPreviewViewport : IDisposable
    {
        private PreviewRenderUtility _utility;
        private ImpostorPreviewContent _content;
        private Vector2 _orbit = new(35f, 20f);
        private float _zoom = 1f;
        private int _orbitControl;

        // Takes ownership of content even if configuring the viewport fails.
        internal void SetParallaxMode(bool disableParallax) =>
            ImpostorAssetCreator.SetParallaxMode(_content.Material, disableParallax);

        internal ImpostorPreviewViewport(ImpostorPreviewContent content)
        {
            _content = content;
            GameObject preview = null;
            try
            {
                _utility = new PreviewRenderUtility();
                _utility.ambientColor = new Color(0.35f, 0.35f, 0.35f);
                _utility.camera.clearFlags = CameraClearFlags.SolidColor;
                _utility.camera.allowHDR = false;
                _utility.camera.fieldOfView = 30f;
                preview = EditorUtility.CreateGameObjectWithHideFlags("Impostor preview", HideFlags.HideAndDontSave,
                    typeof(MeshFilter), typeof(MeshRenderer));
                _utility.AddSingleGO(preview);
                ImpostorAssetCreator.ConfigureRenderer(preview, content.Mesh, content.Material, content.Lighting);
            }
            catch
            {
                if (preview != null) Object.DestroyImmediate(preview);
                Dispose();
                throw;
            }
        }

        internal void Draw(Rect rect, Action repaint)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive, rect);
            var evt = Event.current;
            switch (evt.GetTypeForControl(control))
            {
                case EventType.MouseDown when rect.Contains(evt.mousePosition) && evt.button == 0:
                    GUIUtility.hotControl = _orbitControl = control;
                    evt.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == control:
                    _orbit.x = Mathf.Repeat(_orbit.x + evt.delta.x * 0.6f, 360f);
                    _orbit.y = Mathf.Clamp(_orbit.y + evt.delta.y * 0.6f, -89f, 89f);
                    evt.Use();
                    repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == control:
                    GUIUtility.hotControl = _orbitControl = 0;
                    evt.Use();
                    break;
                case EventType.ScrollWheel when rect.Contains(evt.mousePosition):
                    _zoom = Mathf.Clamp(_zoom * Mathf.Pow(1.08f, evt.delta.y), 0.55f, 4f);
                    evt.Use();
                    repaint();
                    break;
                case EventType.Repaint when rect.width > 1f && rect.height > 1f:
                    GUI.DrawTexture(rect, RenderFrame(rect), ScaleMode.StretchToFill, false);
                    break;
            }
        }

        internal RenderTexture RenderFrame(Rect rect)
        {
            var camera = _utility.camera;
            float aspect = rect.width / rect.height;
            float vertical = camera.fieldOfView * Mathf.Deg2Rad * 0.5f;
            float halfFov = Mathf.Min(vertical, Mathf.Atan(aspect * Mathf.Tan(vertical)));
            float extent = _content.Data.Radius * Mathf.Sqrt(2f);
            float distance = extent / Mathf.Sin(halfFov) * 1.08f * _zoom;
            var rotation = Quaternion.Euler(_orbit.y, _orbit.x, 0f);
            camera.transform.SetPositionAndRotation(_content.Data.Center - rotation * Vector3.forward * distance, rotation);
            camera.nearClipPlane = Mathf.Max(0.000001f, distance - extent * 1.5f);
            camera.farClipPlane = distance + extent * 1.5f;

            Texture frame;
            _utility.BeginPreview(rect, null);
            try
            {
                _utility.Render(allowScriptableRenderPipeline: true, updatefov: false);
            }
            finally
            {
                frame = _utility.EndPreview();
            }
            return (RenderTexture)frame;
        }

        public void Dispose()
        {
            if (_orbitControl != 0 && GUIUtility.hotControl == _orbitControl) GUIUtility.hotControl = 0;
            _orbitControl = 0;
            try
            {
                _utility?.Cleanup();
            }
            finally
            {
                _utility = null;
                _content?.Dispose();
                _content = null;
            }
        }
    }
}
