using JetForge.KSP;
using UnityEngine;

namespace JetForge.UI
{
    // A single invalid slider aborts KSP's entire CreatePartList, before it
    // reaches the engine designer event. Check the actual controls on this
    // engine instance, including modules added after prefab construction.
    [KSPAddon(KSPAddon.Startup.EditorAny, false)]
    public sealed class JetForgeEnginePaw : MonoBehaviour
    {
        private void Start()
        {
            GameEvents.onPartActionUICreate.Add(PrepareEngineMenu);
        }

        private void OnDestroy()
        {
            GameEvents.onPartActionUICreate.Remove(PrepareEngineMenu);
        }

        // KSP records the target instance for each event delegate.
        private void PrepareEngineMenu(Part part)
        {
            if (part == null || part.Modules == null ||
                part.FindModuleImplementing<ModuleJetForgeEngine>() == null) return;

            UIPartActionController controller = UIPartActionController.Instance;
            if (controller == null) return;
            foreach (PartModule module in part.Modules)
            {
                if (module == null || !module.isEnabled || module.Fields == null) continue;
                foreach (BaseField field in module.Fields)
                {
                    if (field == null || !field.guiActiveEditor || field.uiControlEditor == null) continue;
                    // Use KSP's actual prefab lookup. Some custom controls derive
                    // from UI_FloatRange but implement their own value conversion.
                    var controlType = field.uiControlEditor.GetType();
                    var prefab = controller.GetFieldControl(controlType);
                    if (prefab == null || prefab.GetType() != typeof(UIPartActionFloatRange)) continue;

                    // UIPartActionFloatRange.GetFieldValue unboxes a Single from
                    // field.host. Even a boxed Double cannot be read this way.
                    object value = field.GetValue(field.host);
                    if (value is float) continue;

                    bool canShow = value != null && controller.GetFieldControl(typeof(UI_Label)) is UIPartActionLabel;
                    if (canShow)
                    {
                        var label = new UI_Label();
                        label.Setup(field);
                        field.uiControlEditor = label;
                    }
                    else field.guiActiveEditor = false;

                    Debug.LogWarning("[JetForge] PAW " + module.moduleName + "." + field.name +
                        " (" + controlType.Name + ", " + (value == null ? "null" : value.GetType().Name) +
                        ") " + (canShow ? "using read-only editor label" : "skipped invalid editor field"));
                }
            }
        }
    }
}
