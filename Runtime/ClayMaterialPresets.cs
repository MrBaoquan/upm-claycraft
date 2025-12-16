using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

public enum ClayMode
{
    None,
    RawClay,
    FiredCeramic
}

[ExecuteAlways]
public class ClayMaterialPresets : MonoBehaviour
{
    [Header("Current Mode")]
    public ClayMode currentMode = ClayMode.None;
    public bool livePreview = true;

    public Material targetMaterial;

    [Header("Textures")]
    public Texture2D baseAlbedo;
    public Texture2D roughNormal;
    public Texture2D paintedMask; // optional

    [Header("Wet Clay (Raw) Preset")]
    public Color rawAlbedoTint = new Color(0.68f, 0.52f, 0.42f, 1f);
    public float rawMetallic = 0.0f;
    public float rawSmoothness = 0.25f;

    [Range(0f, 1f)]
    public float rawRoughnessStrength = 0.65f;
    public Vector2 rawRoughnessTiling = new Vector2(6f, 6f);

    [Range(0f, 1f)]
    public float rawWetAmount = 0.78f;

    [Range(0f, 1f)]
    public float rawWetDarken = 0.48f;

    [Range(0f, 2f)]
    public float rawWetSaturation = 1.35f;

    [Range(1f, 20f)]
    public float rawWetVariation = 8.5f;

    [Range(0f, 2f)]
    public float rawSpecularHighlight = 0.82f;

    [Range(1f, 50f)]
    public float rawSpecularSharpness = 18.0f;

    public Color rawSubsurfaceColor = new Color(0.92f, 0.70f, 0.55f, 1f);

    [Range(0.5f, 8f)]
    public float rawSubsurfacePower = 3.5f;

    [Range(0f, 2f)]
    public float rawSubsurfaceScale = 0.4f;

    [Header("Fired Ceramic Preset")]
    public Color firedAlbedoTint = new Color(0.88f, 0.82f, 0.75f, 1f);
    public float firedMetallic = 0.0f;
    public float firedSmoothness = 0.68f;

    [Range(0f, 1f)]
    public float firedRoughnessStrength = 0.12f;
    public Vector2 firedRoughnessTiling = new Vector2(3.5f, 3.5f);

    [Range(0f, 1f)]
    public float firedWetAmount = 0.05f;

    [Range(0f, 1f)]
    public float firedWetDarken = 0.15f;

    [Range(0f, 2f)]
    public float firedWetSaturation = 1.0f;

    [Range(1f, 20f)]
    public float firedWetVariation = 5.0f;

    [Range(0f, 2f)]
    public float firedSpecularHighlight = 0.25f;

    [Range(1f, 50f)]
    public float firedSpecularSharpness = 12.0f;

    public Color firedSubsurfaceColor = new Color(0.95f, 0.85f, 0.78f, 1f);

    [Range(0.5f, 8f)]
    public float firedSubsurfacePower = 2.0f;

    [Range(0f, 2f)]
    public float firedSubsurfaceScale = 0.15f;

    public void ApplyRawClay()
    {
        if (targetMaterial == null)
            return;
        if (baseAlbedo != null)
            targetMaterial.SetTexture("_MainTex", baseAlbedo);
        if (roughNormal != null)
            targetMaterial.SetTexture("_RoughnessTex", roughNormal);
        targetMaterial.SetColor("_Albedo", rawAlbedoTint);
        targetMaterial.SetFloat("_Metallic", rawMetallic);
        targetMaterial.SetFloat("_Smoothness", rawSmoothness);
        targetMaterial.SetFloat("_RoughnessStrength", rawRoughnessStrength);
        targetMaterial.SetVector(
            "_RoughnessTiling",
            new Vector4(rawRoughnessTiling.x, rawRoughnessTiling.y, 0, 0)
        );

        // Wet clay properties
        targetMaterial.SetFloat("_WetAmount", rawWetAmount);
        targetMaterial.SetFloat("_WetDarken", rawWetDarken);
        targetMaterial.SetFloat("_WetSaturation", rawWetSaturation);
        targetMaterial.SetFloat("_WetVariation", rawWetVariation);
        targetMaterial.SetFloat("_SpecularHighlight", rawSpecularHighlight);
        targetMaterial.SetFloat("_SpecularSharpness", rawSpecularSharpness);
        targetMaterial.SetColor("_SubsurfaceColor", rawSubsurfaceColor);
        targetMaterial.SetFloat("_SubsurfacePower", rawSubsurfacePower);
        targetMaterial.SetFloat("_SubsurfaceScale", rawSubsurfaceScale);
    }

    public void ApplyFiredCeramic()
    {
        if (targetMaterial == null)
            return;
        if (baseAlbedo != null)
            targetMaterial.SetTexture("_MainTex", baseAlbedo);
        if (roughNormal != null)
            targetMaterial.SetTexture("_RoughnessTex", roughNormal);
        targetMaterial.SetColor("_Albedo", firedAlbedoTint);
        targetMaterial.SetFloat("_Metallic", firedMetallic);
        targetMaterial.SetFloat("_Smoothness", firedSmoothness);
        targetMaterial.SetFloat("_RoughnessStrength", firedRoughnessStrength);
        targetMaterial.SetVector(
            "_RoughnessTiling",
            new Vector4(firedRoughnessTiling.x, firedRoughnessTiling.y, 0, 0)
        );

        // Fired ceramic properties (mostly dry)
        targetMaterial.SetFloat("_WetAmount", firedWetAmount);
        targetMaterial.SetFloat("_WetDarken", firedWetDarken);
        targetMaterial.SetFloat("_WetSaturation", firedWetSaturation);
        targetMaterial.SetFloat("_WetVariation", firedWetVariation);
        targetMaterial.SetFloat("_SpecularHighlight", firedSpecularHighlight);
        targetMaterial.SetFloat("_SpecularSharpness", firedSpecularSharpness);
        targetMaterial.SetColor("_SubsurfaceColor", firedSubsurfaceColor);
        targetMaterial.SetFloat("_SubsurfacePower", firedSubsurfacePower);
        targetMaterial.SetFloat("_SubsurfaceScale", firedSubsurfaceScale);
    }

    public void ApplyCurrentMode()
    {
        switch (currentMode)
        {
            case ClayMode.RawClay:
                ApplyRawClay();
                break;
            case ClayMode.FiredCeramic:
                ApplyFiredCeramic();
                break;
        }
    }

    void OnValidate()
    {
        if (livePreview && currentMode != ClayMode.None)
        {
            ApplyCurrentMode();
        }
    }

#if UNITY_EDITOR
    [CustomEditor(typeof(ClayMaterialPresets))]
    public class ClayMaterialPresetsEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            ClayMaterialPresets t = (ClayMaterialPresets)target;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Quick Apply", EditorStyles.boldLabel);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Raw Clay", GUILayout.Height(30)))
            {
                t.currentMode = ClayMode.RawClay;
                t.ApplyRawClay();
                EditorUtility.SetDirty(t);
                EditorUtility.SetDirty(t.targetMaterial);
            }
            if (GUILayout.Button("Fired Ceramic", GUILayout.Height(30)))
            {
                t.currentMode = ClayMode.FiredCeramic;
                t.ApplyFiredCeramic();
                EditorUtility.SetDirty(t);
                EditorUtility.SetDirty(t.targetMaterial);
            }
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.Space();
            if (t.currentMode != ClayMode.None)
            {
                string previewStatus = t.livePreview
                    ? "Live Preview: ON (parameters update in real-time)"
                    : "Live Preview: OFF";
                string statusMessage = $"Current Mode: {t.currentMode}\n{previewStatus}";
                EditorGUILayout.HelpBox(statusMessage, MessageType.Info);
            }
        }
    }
#endif
}
