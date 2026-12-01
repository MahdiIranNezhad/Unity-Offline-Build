using UnityEditor;
using UnityEngine;

namespace OfflineBuildSupport
{
    /// <summary>Project Settings > Offline Build Support.</summary>
    internal sealed class OfflineBuildSettingsProvider : SettingsProvider
    {
        internal const string SettingsPath = "Project/Offline Build Support";
        private SerializedObject _serialized;

        private OfflineBuildSettingsProvider()
            : base(SettingsPath, SettingsScope.Project, new[] { "offline", "gradle", "maven", "mirror", "android" })
        {
        }

        [SettingsProvider]
        private static SettingsProvider Create() => new OfflineBuildSettingsProvider();

        public override void OnActivate(string searchContext, UnityEngine.UIElements.VisualElement rootElement)
        {
            OfflineBuildSettings.instance.hideFlags &= ~HideFlags.NotEditable;
            _serialized = new SerializedObject(OfflineBuildSettings.instance);
        }

        public override void OnGUI(string searchContext)
        {
            if (_serialized == null || _serialized.targetObject == null)
                _serialized = new SerializedObject(OfflineBuildSettings.instance);

            _serialized.Update();
            EditorGUILayout.HelpBox(
                "Android builds use local mirrors of the Gradle and Unity Package Manager dependencies when the " +
                "machine is offline. Online builds are unchanged; every online session and build refreshes the mirrors.",
                MessageType.Info);

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(_serialized.FindProperty("enabled"));
            EditorGUILayout.PropertyField(_serialized.FindProperty("networkMode"));
            EditorGUILayout.PropertyField(_serialized.FindProperty("probeHosts"), true);
            EditorGUILayout.PropertyField(_serialized.FindProperty("mavenMirrorPath"));
            EditorGUILayout.PropertyField(_serialized.FindProperty("packageMirrorPath"));
            EditorGUILayout.PropertyField(_serialized.FindProperty("refreshOnEditorLoad"));
            EditorGUILayout.PropertyField(_serialized.FindProperty("refreshBeforeBuild"));
            EditorGUILayout.PropertyField(_serialized.FindProperty("extraPackages"), true);
            if (EditorGUI.EndChangeCheck())
            {
                _serialized.ApplyModifiedProperties();
                OfflineBuildSettings.instance.SaveSettings();
            }

            OfflineBuildSnapshot snapshot = OfflineBuildSettings.instance.Snapshot();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Effective values", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.TextField("Network mode", snapshot.NetworkMode.ToString());
                EditorGUILayout.TextField("Maven mirror", snapshot.MavenMirror);
                EditorGUILayout.TextField("Package mirror", snapshot.PackageMirror);
                EditorGUILayout.TextField("Gradle cache", OfflineBuildEnvironment.GradleModuleCache);
                EditorGUILayout.TextField("Unity package cache", OfflineBuildEnvironment.UnityGlobalCache);
            }

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Refresh Mirrors Now"))
                    OfflineBuildRefresher.RefreshNow();
                if (GUILayout.Button("Open Mirror Folder"))
                    OfflineBuildRefresher.OpenMirrorFolder();
            }
        }

        public override bool HasSearchInterest(string searchContext) => true;
    }
}
