using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UIElements;

namespace ImpostorPlugin.Editor
{
    internal sealed class ImpostorBakeWindow : EditorWindow
    {
        private static readonly string[] AtlasSizes = { "512", "1024", "2048", "4096" };
        private static readonly string[] ViewCounts = { "4", "6", "8", "10", "12", "14", "16" };
        private const string CustomQuality = "Custom";
        private static readonly (string Label, int AtlasSize, int ViewsPerAxis)[] QualityPresets =
        {
            ("Low Quality", 512, 6),
            ("Medium (balanced)", 1024, 8),
            ("High Quality", 2048, 12)
        };

        [SerializeField] private int _atlasSize = 1024;
        [SerializeField] private int _viewsPerAxis = 8;
        [SerializeField] private bool _hemisphere;
        [SerializeField] private bool _disableParallax;
        [SerializeField] private bool _showViews = true;
        [SerializeField] private string _folder = "Assets";

        private int _viewIndex;
        private bool _busy;
        private GameObject _source;
        private GameObject _result;
        private ImpostorData _data;
        private List<BakeMesh> _meshes;
        private ImpostorPreviewViewport _preview;
        private ImpostorPreviewInputs _previewInputs;
        private ImpostorHighlightedViewPreview _highlightedPreview;
        private string _graphicsIssue;

        private Label _sourceLabel, _rendererList, _stats, _folderLabel, _previewHint, _resultPath;
        private Label _estimatedMemory, _savedPngSize;
        private DropdownField _qualityPreset, _atlasPopup, _densityPopup;
        private HelpBox _sourceIssue, _destinationIssue, _previewStatus, _bakeStatus;
        private SliderInt _view;
        private Button _previewButton, _bakeButton, _pingButton;
        private IMGUIContainer _previewPanel;

        [MenuItem("Tools/Impostor/Bake Impostor")]
        private static void Open() => GetWindow<ImpostorBakeWindow>("Impostor Baker");

        private ImpostorBakeSettings Settings => new(_atlasSize, _viewsPerAxis, _hemisphere, _disableParallax);

        private void OnEnable()
        {
            minSize = new Vector2(320f, 300f);
            Selection.selectionChanged += QueueInspection;
            SceneView.duringSceneGui += DrawSceneViews;
            EditorApplication.hierarchyChanged += QueueInspection;
            EditorApplication.projectChanged += OnProjectChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            ObjectChangeEvents.changesPublished += OnObjectChanges;
            Undo.undoRedoPerformed += QueueInspection;
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= QueueInspection;
            SceneView.duringSceneGui -= DrawSceneViews;
            EditorApplication.hierarchyChanged -= QueueInspection;
            EditorApplication.projectChanged -= OnProjectChanged;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.delayCall -= InspectSelection;
            EditorApplication.update -= RefreshHighlightedView;
            ObjectChangeEvents.changesPublished -= OnObjectChanges;
            Undo.undoRedoPerformed -= QueueInspection;
            ClearPreview();
            _highlightedPreview?.Dispose();
            _highlightedPreview = null;
            SceneView.RepaintAll();
        }

        public void CreateGUI()
        {
            var root = rootVisualElement;
            _highlightedPreview?.Dispose();
            _highlightedPreview = null;
            root.Clear();
            // Keep the UXML next to its window script so both can move without a fixed asset GUID.
            var script = MonoScript.FromScriptableObject(this);
            string scriptPath = script != null ? AssetDatabase.GetAssetPath(script) : null;
            var layout = string.IsNullOrEmpty(scriptPath)
                ? null
                : AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Path.ChangeExtension(scriptPath, ".uxml"));
            if (layout == null)
            {
                root.Add(new HelpBox("The Impostor Baker UI could not be loaded. Restore ImpostorBakeWindow.uxml next to its window script.", HelpBoxMessageType.Error));
                return;
            }
            layout.CloneTree(root);

            _sourceLabel = root.Q<Label>("source");
            _rendererList = root.Q<Label>("renderer-list");
            _stats = root.Q<Label>("stats");
            _estimatedMemory = root.Q<Label>("estimated-memory");
            _view = root.Q<SliderInt>("capture-view");
            var highlightedFoldout = root.Q<Foldout>("highlighted-view-preview");
            _highlightedPreview = new ImpostorHighlightedViewPreview(highlightedFoldout);
            highlightedFoldout.RegisterValueChangedCallback(evt =>
            {
                UpdateViewSelector();
                QueueHighlightedView();
            });
            _folderLabel = root.Q<Label>("output-folder");
            _sourceIssue = root.Q<HelpBox>("source-issue");
            _destinationIssue = root.Q<HelpBox>("destination-issue");
            _previewStatus = root.Q<HelpBox>("preview-status");
            _bakeStatus = root.Q<HelpBox>("bake-status");
            _previewHint = root.Q<Label>("preview-hint");
            _previewPanel = root.Q<IMGUIContainer>("preview-viewport");
            _previewButton = root.Q<Button>("generate-preview");
            _bakeButton = root.Q<Button>("bake");
            _pingButton = root.Q<Button>("ping-prefab");
            _resultPath = root.Q<Label>("result-path");
            _savedPngSize = root.Q<Label>("saved-png-size");

            _qualityPreset = root.Q<DropdownField>("quality-preset");
            _qualityPreset.choices = new List<string>(Array.ConvertAll(QualityPresets, preset => preset.Label));
            _qualityPreset.RegisterValueChangedCallback(evt => ApplyQualityPreset(evt.newValue));
            _atlasPopup = root.Q<DropdownField>("atlas");
            _densityPopup = root.Q<DropdownField>("density");
            SetPopup(_atlasPopup, AtlasSizes, _atlasSize, value => _atlasSize = value);
            SetPopup(_densityPopup, ViewCounts, _viewsPerAxis, value => _viewsPerAxis = value);
            var hemisphere = root.Q<Toggle>("hemisphere");
            hemisphere.SetValueWithoutNotify(_hemisphere);
            hemisphere.RegisterValueChangedCallback(evt => { _hemisphere = evt.newValue; InspectSelection(); });
            var disableParallax = root.Q<Toggle>("disable-parallax");
            disableParallax.SetValueWithoutNotify(_disableParallax);
            disableParallax.RegisterValueChangedCallback(evt =>
            {
                _disableParallax = evt.newValue;
                _preview?.SetParallaxMode(_disableParallax);
                _previewPanel.MarkDirtyRepaint();
            });
            var show = root.Q<Toggle>("show-views");
            show.SetValueWithoutNotify(_showViews);
            show.RegisterValueChangedCallback(evt =>
            {
                _showViews = evt.newValue;
                UpdateViewSelector();
                SceneView.RepaintAll();
            });
            _view.RegisterValueChangedCallback(evt =>
            {
                _viewIndex = evt.newValue - 1;
                QueueHighlightedView();
                SceneView.RepaintAll();
            });

            root.Q<Button>("choose-folder").clicked += ChooseFolder;
            _previewPanel.onGUIHandler = DrawPreview;
            _previewButton.clicked += () => RunCapture(preview: true);
            _bakeButton.clicked += () => RunCapture(preview: false);
            _pingButton.clicked += () => { if (_result != null) EditorGUIUtility.PingObject(_result); };

            ShowMessage(_previewStatus, null, HelpBoxMessageType.None);
            ShowMessage(_bakeStatus, null, HelpBoxMessageType.None);
            ShowResult();
            SetVisible(_previewPanel, _preview != null);
            InspectSelection();
        }

        private void SetPopup(DropdownField field, string[] choices, int value, Action<int> assign)
        {
            field.choices = new List<string>(choices);
            field.SetValueWithoutNotify(value.ToString());
            field.RegisterValueChangedCallback(evt => { assign(int.Parse(evt.newValue)); InspectSelection(); });
        }

        private void ApplyQualityPreset(string value)
        {
            int index = Array.FindIndex(QualityPresets, preset => preset.Label == value);
            if (index < 0) return; // Custom describes manual settings; it doesn't apply anything.

            (_, _atlasSize, _viewsPerAxis) = QualityPresets[index];
            _atlasPopup.SetValueWithoutNotify(_atlasSize.ToString());
            _densityPopup.SetValueWithoutNotify(_viewsPerAxis.ToString());
            InspectSelection();
        }

        private void UpdateQualityPreset()
        {
            int index = Array.FindIndex(QualityPresets, preset => preset.AtlasSize == _atlasSize && preset.ViewsPerAxis == _viewsPerAxis);
            bool custom = index < 0;
            var choices = _qualityPreset.choices;
            if (custom && choices.Count == QualityPresets.Length) choices.Add(CustomQuality);
            else if (!custom && choices.Count > QualityPresets.Length) choices.RemoveAt(QualityPresets.Length);
            _qualityPreset.SetValueWithoutNotify(custom ? CustomQuality : QualityPresets[index].Label);
        }

        private void QueueInspection()
        {
            EditorApplication.delayCall -= InspectSelection;
            EditorApplication.delayCall += InspectSelection;
        }

        private static GameObject SelectedSource()
        {
            if (Selection.objects.Length != 1 || Selection.activeObject is not GameObject selected ||
                EditorUtility.IsPersistent(selected) || !selected.scene.IsValid() || !selected.scene.isLoaded ||
                StageUtility.GetCurrentStageHandle() != StageUtility.GetMainStageHandle() ||
                StageUtility.GetStageHandle(selected) != StageUtility.GetMainStageHandle())
                return null;
            return selected;
        }

        private void InspectSelection()
        {
            if (_sourceLabel == null || _busy) return;
            var selected = SelectedSource();
            if (selected != _source) _viewIndex = 0;
            _source = selected;
            _data = null;
            _meshes = null;
            _graphicsIssue = null;
            _sourceLabel.text = _source != null ? _source.name : "No scene object selected";
            _rendererList.text = string.Empty;
            int tile = _atlasSize / _viewsPerAxis;
            _stats.text = $"{_viewsPerAxis * _viewsPerAxis} captures · {tile - 2 * ImpostorData.ImageMargin} usable texels per side ({tile} px tile)";
            UpdateQualityPreset();

            string issue = null;
            try
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode)
                    issue = "Exit Play Mode to inspect, preview or bake captures.";
                else if (_source == null)
                    issue = "Select one object in the scene Hierarchy. To bake a prefab, select an instance in the scene.";
                else
                {
                    (_data, _meshes) = ImpostorBakeOrchestrator.Prepare(_source, Settings);
                    string renderers = _meshes.Count == 1 ? "renderer" : "renderers";
                    _rendererList.text = (_source.GetComponent<LODGroup>() != null ? "LOD0" : "Hierarchy") +
                        $" · {_meshes.Count} {renderers}\n" + string.Join("\n", _meshes.ConvertAll(mesh => mesh.Name));
                    ImpostorBakeOrchestrator.ValidateCapture(_meshes, ImpostorPreviewContent.AtlasResolution);
                }
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                issue = error.Message;
                if (_data != null) _graphicsIssue = issue;
            }

            if (_preview != null && (_graphicsIssue != null || !_previewInputs.Matches(_source, _data, _meshes)))
                InvalidatePreview();
            ImpostorLighting? lighting = _meshes != null ? ImpostorAtlasRenderer.ClassifyLighting(_meshes) : null;
            _estimatedMemory.text = $"Estimated atlas memory: {ImpostorAtlasMetrics.EstimatedMemory(_atlasSize, lighting)}";
            ShowMessage(_sourceIssue, issue, _source == null ? HelpBoxMessageType.Info : HelpBoxMessageType.Error);
            SetVisible(_rendererList, _data != null);
            UpdateViewSelector();
            UpdateActions();
            QueueHighlightedView();
            SceneView.RepaintAll();
        }

        private void UpdateViewSelector()
        {
            int count = _data?.Snapshots.Length ?? 1;
            _viewIndex = Mathf.Clamp(_viewIndex, 0, count - 1);
            _view.highValue = count;
            _view.SetValueWithoutNotify(_viewIndex + 1);
            _view.SetEnabled(_data != null && (_showViews || _highlightedPreview?.Expanded == true));
        }

        private void QueueHighlightedView()
        {
            EditorApplication.update -= RefreshHighlightedView;
            if (_highlightedPreview?.Expanded == true) EditorApplication.update += RefreshHighlightedView;
            else _highlightedPreview?.Clear();
        }

        private void RefreshHighlightedView()
        {
            EditorApplication.update -= RefreshHighlightedView;
            if (_busy || _highlightedPreview == null) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode || SelectedSource() != _source)
            {
                _highlightedPreview.Refresh(null, null, null, 0, null);
                return;
            }
            _highlightedPreview.Refresh(_source, _data, _meshes, _viewIndex, _graphicsIssue);
        }

        private void UpdateActions()
        {
            _folderLabel.text = string.IsNullOrEmpty(_folder) ? "No valid folder selected" : _folder;
            bool validFolder = ImpostorAssetCreator.IsValidDestination(_folder);
            bool validSize = _data == null || _atlasSize <= SystemInfo.maxTextureSize;
            string issue = !validFolder ? "Choose an existing folder inside Assets." :
                !validSize ? $"This device cannot bake a {_atlasSize}px atlas. Choose a smaller atlas." : null;
            ShowMessage(_destinationIssue, issue, HelpBoxMessageType.Error);
            bool validSource = _data != null && _graphicsIssue == null && !_busy;
            _previewButton.SetEnabled(validSource);
            _bakeButton.SetEnabled(validSource && validFolder && validSize);
        }

        private void ChooseFolder()
        {
            string path = EditorUtility.OpenFolderPanel("Choose an output folder inside Assets", Application.dataPath, "");
            if (string.IsNullOrEmpty(path)) return;
            _folder = Path.GetFullPath(path).TrimEnd('/', '\\').Equals(Path.GetFullPath(Application.dataPath), StringComparison.OrdinalIgnoreCase)
                ? "Assets" : FileUtil.GetProjectRelativePath(path)?.Replace('\\', '/');
            UpdateActions();
        }

        private void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode) _highlightedPreview?.Clear();
            if (state == PlayModeStateChange.ExitingEditMode && _preview != null)
            {
                ClearPreview();
                _previewHint.text = "Generate a new preview in Edit Mode.";
            }
            QueueInspection();
        }

        private void OnObjectChanges(ref ObjectChangeEventStream stream)
        {
            if (_source == null) return;
            for (int i = 0; i < stream.length; i++)
            {
                var kind = stream.GetEventType(i);
                if (kind == ObjectChangeKind.ChangeGameObjectOrComponentProperties)
                {
                    stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
#if UNITY_6000_4_OR_NEWER
                    var changed = EditorUtility.EntityIdToObject(change.entityId);
#else
                    // Early Unity 6.3 patches don't expose EntityIdToObject.
#pragma warning disable CS0618
                    var changed = EditorUtility.InstanceIDToObject((int)change.instanceId);
#pragma warning restore CS0618
#endif
                    var transform = changed is GameObject go ? go.transform : (changed as Component)?.transform;
                    if (transform == null || (!transform.IsChildOf(_source.transform) && !_source.transform.IsChildOf(transform)))
                        continue;
                }
                else if (kind is not (ObjectChangeKind.ChangeAssetObjectProperties or ObjectChangeKind.UpdatePrefabInstances or
                    ObjectChangeKind.ChangeGameObjectStructure or ObjectChangeKind.ChangeGameObjectStructureHierarchy))
                    continue;

                QueueInspection();
                return;
            }
        }

        private void OnProjectChanged()
        {
            if (_previewInputs?.AssetsReimported() == true) InvalidatePreview();
            bool highlightedAssetsChanged = _highlightedPreview?.InvalidateReimportedAssets() == true;
            if (_folderLabel != null) UpdateActions();
            if (_resultPath != null) ShowResult();
            if (_preview == null || highlightedAssetsChanged) QueueInspection();
        }

        private void DrawSceneViews(SceneView scene)
        {
            if (!_showViews || !scene.drawGizmos || _data == null || _source == null || !_source.activeInHierarchy ||
                Selection.activeObject != _source || Event.current.type != EventType.Repaint || EditorApplication.isPlayingOrWillChangePlaymode ||
                StageUtility.GetCurrentStageHandle() != StageUtility.GetMainStageHandle()) return;
            ImpostorCaptureHandles.Draw(_data, _source.transform.localToWorldMatrix, _viewIndex);
        }

        internal void RunCapture(bool preview, Func<int, int, bool> reportProgress = null)
        {
            if (_busy || EditorApplication.isPlayingOrWillChangePlaymode) return;
            var source = SelectedSource();
            if (source != _source) InspectSelection();
            var status = preview ? _previewStatus : _bakeStatus;
            ShowMessage(status, null, HelpBoxMessageType.None);
            string action = preview ? "Generating preview" : "Baking impostor";
            reportProgress ??= (index, total) => EditorUtility.DisplayCancelableProgressBar(action,
                $"Capturing view {index + 1} of {total}", (float)index / total);

            _busy = true;
            UpdateActions();
            try
            {
                if (preview)
                {
                    ClearPreview();
                    (_data, _meshes) = ImpostorBakeOrchestrator.Prepare(source, Settings);
                    var inputs = new ImpostorPreviewInputs(source, _data, _meshes);
                    _preview = new ImpostorPreviewViewport(ImpostorBakeOrchestrator.Preview(_data, _meshes, reportProgress));
                    _previewInputs = inputs;
                    _previewHint.text = "Drag to orbit · Scroll to zoom";
                    SetVisible(_previewPanel, true);
                    _previewPanel.MarkDirtyRepaint();
                }
                else
                {
                    _result = ImpostorBakeOrchestrator.Bake(source, Settings, _folder, reportProgress);
                    ShowResult();
                    ShowMessage(status, "Bake complete. The prefab and its textures are ready to use.", HelpBoxMessageType.Info);
                }
            }
            catch (OperationCanceledException)
            {
                ShowMessage(status, preview ? "Preview cancelled." : "Bake cancelled. No output was written.", HelpBoxMessageType.Info);
            }
            catch (Exception error)
            {
                ShowMessage(status, error.Message, HelpBoxMessageType.Error);
            }
            finally
            {
                EditorUtility.ClearProgressBar();
                _busy = false;
                if (preview && _preview == null) _previewHint.text = "Generate a preview to inspect the impostor.";
                UpdateActions();
                QueueHighlightedView();
                SceneView.RepaintAll();
            }
        }

        private void ShowResult()
        {
            bool hasResult = _result != null && AssetDatabase.Contains(_result);
            _resultPath.text = hasResult ? AssetDatabase.GetAssetPath(_result) : string.Empty;
            long bytes = 0;
            bool hasSize = hasResult && ImpostorAtlasMetrics.TryGetSavedPngBytes(_result, out bytes);
            _savedPngSize.text = hasSize ? $"Saved PNG size: {ImpostorAtlasMetrics.FormatPngSize(bytes)}" : "Saved PNG size: unavailable";
            _savedPngSize.tooltip = hasSize ? $"{bytes} bytes across the saved atlas PNGs." : string.Empty;
            SetVisible(_savedPngSize, hasResult);
            SetVisible(_resultPath, hasResult);
            SetVisible(_pingButton, hasResult);
        }

        private void DrawPreview()
        {
            if (_preview == null) return;
            var rect = GUILayoutUtility.GetRect(1f, 230f, GUILayout.ExpandWidth(true));
            try { _preview.Draw(rect, _previewPanel.MarkDirtyRepaint); }
            catch (Exception error) when (error is not ExitGUIException)
            {
                ClearPreview();
                _previewHint.text = "The preview could not be displayed.";
                ShowMessage(_previewStatus, error.Message, HelpBoxMessageType.Error);
            }
        }

        private void ClearPreview()
        {
            _preview?.Dispose();
            _preview = null;
            _previewInputs = null;
            if (_previewPanel != null) SetVisible(_previewPanel, false);
        }

        private void InvalidatePreview()
        {
            ClearPreview();
            _previewHint.text = "Capture inputs changed. Generate a new preview to see the current result.";
        }

        private static void SetVisible(VisualElement element, bool visible) =>
            element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        private static void ShowMessage(HelpBox box, string message, HelpBoxMessageType type)
        {
            box.text = message ?? string.Empty;
            box.messageType = type;
            SetVisible(box, !string.IsNullOrEmpty(message));
        }
    }
}
