using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace ImpostorPlugin.Editor
{
    internal static class ImpostorCaptureHandles
    {
        internal static Matrix4x4 ClipToWorld(ImpostorData data, int viewIndex, Matrix4x4 localToWorld) =>
            localToWorld * (ImpostorAtlasRenderer.CaptureProjection(data) *
                ImpostorAtlasRenderer.CaptureView(data.Snapshots[viewIndex])).inverse;

        internal static void Draw(ImpostorData data, Matrix4x4 localToWorld, int viewIndex)
        {
            var previousDepth = Handles.zTest;
            try
            {
                Handles.zTest = CompareFunction.Always;
                using (new Handles.DrawingScope(new Color(0.35f, 0.85f, 1f, 0.75f), Matrix4x4.identity))
                {
                    foreach (var snapshot in data.Snapshots)
                        DrawPoint(localToWorld.MultiplyPoint3x4(snapshot.position), 0.035f);
                }

                var selected = localToWorld.MultiplyPoint3x4(data.Snapshots[viewIndex].position);
                var center = localToWorld.MultiplyPoint3x4(data.Center);
                using (new Handles.DrawingScope(new Color(1f, 0.78f, 0.25f), Matrix4x4.identity))
                {
                    DrawPoint(selected, 0.075f);
                    Handles.Label(selected, $"  View {viewIndex + 1}");
                    var direction = center - selected;
                    if (direction.sqrMagnitude > 0f)
                        Handles.ArrowHandleCap(0, selected, Quaternion.LookRotation(direction), direction.magnitude,
                            EventType.Repaint);
                    DrawFrustum(ClipToWorld(data, viewIndex, localToWorld));
                }
            }
            finally
            {
                Handles.zTest = previousDepth;
            }
        }

        private static void DrawPoint(Vector3 position, float scale) =>
            Handles.DotHandleCap(0, position, Quaternion.identity, HandleUtility.GetHandleSize(position) * scale,
                EventType.Repaint);

        private static void DrawFrustum(Matrix4x4 clipToWorld)
        {
            Vector3 Corner(int index, int depth) => clipToWorld.MultiplyPoint3x4(new Vector3(
                index is 0 or 3 ? -1f : 1f, index < 2 ? -1f : 1f, depth));

            for (int i = 0; i < 4; i++)
            {
                int next = (i + 1) % 4;
                Handles.DrawLine(Corner(i, -1), Corner(next, -1));
                Handles.DrawLine(Corner(i, 1), Corner(next, 1));
                Handles.DrawDottedLine(Corner(i, -1), Corner(i, 1), 4f);
            }
        }
    }
}
