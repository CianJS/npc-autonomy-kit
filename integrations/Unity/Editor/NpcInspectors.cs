using Npc.Unity;
using UnityEditor;
using UnityEngine;

namespace Npc.Editor
{
    [CustomEditor(typeof(AutonomousNpc))]
    internal sealed class CharacterInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var template = serializedObject.FindProperty("Template");
            var profile = serializedObject.FindProperty("Profile");
            EditorGUILayout.PropertyField(template);
            if (template.objectReferenceValue)
            {
                EditorGUILayout.PropertyField(profile.FindPropertyRelative("Id"));
                EditorGUILayout.PropertyField(profile.FindPropertyRelative("DisplayName"));
                EditorGUILayout.HelpBox("Each instance needs a stable Id. Leave Display Name blank for the template name.", MessageType.Info);
            }
            else EditorGUILayout.PropertyField(profile, true);
            DrawPropertiesExcluding(serializedObject, "m_Script", "Template", "Profile");
            serializedObject.ApplyModifiedProperties();
            var npc = (AutonomousNpc)target;
            var config = npc.Template ? npc.Template.Settings : npc.Profile;
            if (config.EnableActions && (config.Actions == null || config.Actions.Length == 0))
                EditorGUILayout.HelpBox("Add an action or turn off Enable Actions for a dialogue-only character.", MessageType.Warning);
            if (npc.ActionExecutor && npc.ActionExecutor is not INpcActionExecutor)
                EditorGUILayout.HelpBox("Action Executor needs INpcActionExecutor. Add NPC Action Relay for Inspector events.", MessageType.Error);
            if (!npc.GetComponent<NpcDialogue>() && GUILayout.Button("Add NPC Dialogue"))
                Undo.AddComponent<NpcDialogue>(npc.gameObject);
        }
    }

    [CustomEditor(typeof(NpcDialogue))]
    internal sealed class DialogueInspector : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var dialogue = (NpcDialogue)target;
            if (dialogue.View && dialogue.View is not INpcDialogueView)
                EditorGUILayout.HelpBox("Use NPC Dialogue Panel, NPC Bubble or a component implementing INpcDialogueView.", MessageType.Error);
            if (dialogue.EnableModel && !dialogue.LocalModel)
                EditorGUILayout.HelpBox("Assign NPC Local Model or provide a game service using SetService.", MessageType.Info);
            else if (dialogue.EnableModel && !dialogue.LocalModel.Installed)
                EditorGUILayout.HelpBox("Install com.cianjs.npc-local-llm to use this model component.", MessageType.Warning);
            if (Application.isPlaying && dialogue.isActiveAndEnabled && GUILayout.Button("Preview UI without a model"))
                dialogue.ShowLine("Hello!  ·  반가워요.");
        }
    }
}
