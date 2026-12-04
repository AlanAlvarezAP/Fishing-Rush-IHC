using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

/// <summary>
/// Hace que un canvas del HUD (puntaje, tiempo, estado, avisos, minijuego de pesca) se dibuje
/// SIEMPRE encima de lo 3D.
///
/// Por que hacia falta: estos canvas estan en "Screen Space - Camera" (a 1 m de la camara) o, en VR,
/// en el mundo frente a los ojos. En esos modos la UI respeta la profundidad, asi que cualquier cosa
/// 3D mas cerca que el HUD lo tapa: el pescador visto desde la camara del bote, la cana, el bote...
/// Aqui cada imagen y texto del canvas usa una copia de su material con ZTest Always (no se compara
/// con la profundidad), y el canvas se dibuja despues que los demas.
///
/// Lo agregan solos AnunciosUI (Canvas_GameHUD) y FishingHUDManager (Canvas_FishingHUD): no hay
/// que ponerlo a mano. Revisa cada medio segundo los elementos nuevos o que cambiaron de fuente.
/// </summary>
[DisallowMultipleComponent]
public class UISiempreEncima : MonoBehaviour
{
    [Tooltip("Orden del canvas respecto a otros canvas de la misma camara (mas alto = encima)")]
    public int ordenCanvas = 50;

    private static readonly int ZTestId = Shader.PropertyToID("unity_GUIZTestMode");

    // Material original -> copia "encima". Compartidas entre canvas para no duplicar materiales.
    private static readonly Dictionary<Material, Material> copias = new Dictionary<Material, Material>();
    private static readonly HashSet<Material> nuestras = new HashSet<Material>();

    private Canvas canvas;
    private float proximaRevision = 0f;
    private readonly List<Graphic> graficos = new List<Graphic>();

    /// <summary>Agrega el componente al canvas si aun no lo tiene.</summary>
    public static void Asegurar(GameObject canvasGO)
    {
        if (canvasGO != null && canvasGO.GetComponent<UISiempreEncima>() == null)
            canvasGO.AddComponent<UISiempreEncima>();
    }

    private void Awake()
    {
        canvas = GetComponent<Canvas>();
    }

    private void OnEnable()
    {
        proximaRevision = 0f;
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < proximaRevision) return;
        proximaRevision = Time.unscaledTime + 0.5f;
        Aplicar();
    }

    private void Aplicar()
    {
        if (canvas != null && canvas.isRootCanvas && canvas.sortingOrder < ordenCanvas)
            canvas.sortingOrder = ordenCanvas;

        graficos.Clear();
        GetComponentsInChildren(true, graficos);

        foreach (Graphic g in graficos)
        {
            if (g == null || g is TMP_SubMeshUI) continue; // partes internas de TMP: se dejan como estan

            if (g is TMP_Text tmp)
            {
                Material m = tmp.fontSharedMaterial;
                if (m == null || nuestras.Contains(m)) continue;
                tmp.fontSharedMaterial = Copia(m);
            }
            else
            {
                Material m = g.material; // si no tiene, devuelve el material por defecto de la UI
                if (m == null || nuestras.Contains(m)) continue;
                g.material = Copia(m);
            }
        }
    }

    private static Material Copia(Material original)
    {
        if (!copias.TryGetValue(original, out Material copia) || copia == null)
        {
            copia = new Material(original) { name = original.name + " (HUD encima)" };
            copia.SetInt(ZTestId, (int)CompareFunction.Always);
            copias[original] = copia;
            nuestras.Add(copia);
        }
        return copia;
    }
}
