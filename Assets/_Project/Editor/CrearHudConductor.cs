using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using TMPro;

/// <summary>
/// Herramienta de editor (no va en las builds).
/// Menu de Unity:  Fishing Rush > Crear HUD del conductor
///
/// Copia del HUD del pescador (Canvas_GameHUD) los paneles de TIEMPO y PUNTAJE dentro de
/// Canvas_Boat (el canvas de los controles de la tablet, Screen Space - Overlay):
///   Canvas_Boat/Panel_InfoConductor/Tile_time_Conductor       (arriba al centro)
///   Canvas_Boat/Panel_InfoConductor/Tile_FishCount_Conductor  (arriba a la derecha)
/// Cada texto copiado lleva EspejoTextoHUD, que copia el texto del original (TimerText y
/// CountText), asi siempre muestran lo mismo que el pescador. Canvas_Boat solo se ve durante la
/// partida y solo en la tablet, asi que estos paneles tambien.
///
/// Se puede volver a ejecutar: borra la copia anterior y la crea de nuevo (por ejemplo si cambias
/// el diseno de los paneles del pescador). Tamano y posicion se ajustan abajo (constantes) o a
/// mano despues en el inspector. Todo se puede deshacer con Ctrl+Z.
/// </summary>
public static class CrearHudConductor
{
    private const string NOMBRE_PANEL = "Panel_InfoConductor";
    private const string NOMBRE_TILE_TIEMPO = "Tile_time";
    private const string NOMBRE_TILE_PUNTAJE = "Tile_FishCount";

    // Canvas_Boat usa tamano de pixeles constante (como los botones de control, de 150x80)
    private const float ESCALA = 0.4f;      // el panel original mide 600x200 -> 240x80 px
    private const float MARGEN = 20f;       // px desde el borde de la pantalla

    [MenuItem("Fishing Rush/Crear HUD del conductor")]
    private static void Crear()
    {
        const string TITULO = "Crear HUD del conductor";

        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog(TITULO, "Sal del modo Play antes de usar esta herramienta.", "OK");
            return;
        }

        MenuMismaEscena menu = Object.FindObjectOfType<MenuMismaEscena>(true);
        if (menu == null || menu.canvasGameHUD == null || menu.canvasControlesBote == null)
        {
            EditorUtility.DisplayDialog(TITULO,
                "No se encontro MenuMismaEscena con 'Canvas Game HUD' y 'Canvas Controles Bote' asignados. Abre la escena Main.", "OK");
            return;
        }

        Transform hud = menu.canvasGameHUD.transform;
        Transform canvasBote = menu.canvasControlesBote.transform;

        Transform tileTiempo = BuscarHijo(hud, NOMBRE_TILE_TIEMPO);
        Transform tilePuntaje = BuscarHijo(hud, NOMBRE_TILE_PUNTAJE);

        TMP_Text textoTiempo = TextoDe<FishingTimerHUD>("timerText");
        TMP_Text textoPuntaje = TextoDe<FishingCounterManager>("fishCountText"); // (archivo FishingCount.cs)

        List<string> faltan = new List<string>();
        if (tileTiempo == null) faltan.Add($"{NOMBRE_TILE_TIEMPO} dentro de {hud.name}");
        if (tilePuntaje == null) faltan.Add($"{NOMBRE_TILE_PUNTAJE} dentro de {hud.name}");
        if (textoTiempo == null) faltan.Add("FishingTimerHUD con 'Timer Text' asignado");
        if (textoPuntaje == null) faltan.Add("FishingCounterManager con 'Fish Count Text' asignado");
        if (faltan.Count > 0)
        {
            EditorUtility.DisplayDialog(TITULO, "No se encontro:\n- " + string.Join("\n- ", faltan), "OK");
            return;
        }

        Undo.SetCurrentGroupName(TITULO);
        int grupo = Undo.GetCurrentGroup();

        // Volver a ejecutar: se borra la copia anterior
        Transform anterior = canvasBote.Find(NOMBRE_PANEL);
        if (anterior != null) Undo.DestroyObjectImmediate(anterior.gameObject);

        // Contenedor a pantalla completa, que no bloquea los toques
        GameObject panel = new GameObject(NOMBRE_PANEL, typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(panel, TITULO);
        panel.layer = canvasBote.gameObject.layer;
        RectTransform rtPanel = (RectTransform)panel.transform;
        rtPanel.SetParent(canvasBote, false);
        rtPanel.anchorMin = Vector2.zero;
        rtPanel.anchorMax = Vector2.one;
        rtPanel.offsetMin = Vector2.zero;
        rtPanel.offsetMax = Vector2.zero;
        rtPanel.SetAsFirstSibling(); // detras de los botones y de los avisos

        List<string> informe = new List<string>();
        Copiar(tileTiempo, textoTiempo, rtPanel, new Vector2(0.5f, 1f), new Vector2(0f, -MARGEN), informe);
        Copiar(tilePuntaje, textoPuntaje, rtPanel, new Vector2(1f, 1f), new Vector2(-MARGEN, -MARGEN), informe);

        Undo.CollapseUndoOperations(grupo);
        EditorSceneManager.MarkSceneDirty(canvasBote.gameObject.scene);
        Selection.activeGameObject = panel;

        EditorUtility.DisplayDialog(TITULO,
            "Listo. Se creo " + canvasBote.name + "/" + NOMBRE_PANEL + ":\n- " + string.Join("\n- ", informe) +
            "\n\nGuarda la escena (Ctrl+S). Para verlo en el editor, activa " + canvasBote.name +
            " un momento (normalmente esta apagado hasta que empieza la partida).", "OK");
    }

    /// <summary>Copia un panel del HUD del pescador y enlaza su texto al original.</summary>
    private static void Copiar(Transform original, TMP_Text textoOriginal, RectTransform padre,
                               Vector2 esquina, Vector2 posicion, List<string> informe)
    {
        GameObject copia = Object.Instantiate(original.gameObject, padre, false);
        Undo.RegisterCreatedObjectUndo(copia, "Crear HUD del conductor");
        copia.name = original.name + "_Conductor";
        copia.SetActive(true);
        CambiarCapa(copia.transform, padre.gameObject.layer);

        // Solo lo visual: fuera cualquier script que no sea de UI (por si el original tuviera alguno)
        foreach (MonoBehaviour mb in copia.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null) continue;
            string ns = mb.GetType().Namespace ?? "";
            if (ns.StartsWith("UnityEngine") || ns.StartsWith("TMPro")) continue;
            Object.DestroyImmediate(mb);
        }

        // Que no tapen los toques de los botones de control
        foreach (Graphic g in copia.GetComponentsInChildren<Graphic>(true)) g.raycastTarget = false;

        // El panel ocupa lo mismo que su cara (600x200) y se pega a la esquina pedida
        RectTransform rt = (RectTransform)copia.transform;
        Vector2 tamano = new Vector2(600f, 200f);
        RectTransform cara = BuscarCara(rt);
        if (cara != null)
        {
            tamano = cara.sizeDelta;
            cara.anchorMin = cara.anchorMax = new Vector2(0.5f, 0.5f);
            cara.pivot = new Vector2(0.5f, 0.5f);
            cara.anchoredPosition = Vector2.zero;
        }

        rt.anchorMin = rt.anchorMax = esquina;
        rt.pivot = esquina;
        rt.sizeDelta = tamano;
        rt.localScale = new Vector3(ESCALA, ESCALA, 1f);
        rt.localRotation = Quaternion.identity;
        rt.anchoredPosition = posicion;

        // Texto que se copia del original
        string ruta = RutaRelativa(original, textoOriginal.transform);
        Transform destino = ruta != null ? copia.transform.Find(ruta) : null;
        TMP_Text textoCopia = destino != null ? destino.GetComponent<TMP_Text>() : null;

        if (textoCopia == null)
        {
            informe.Add(copia.name + " (AVISO: no se encontro su texto; enlaza EspejoTextoHUD a mano)");
            return;
        }

        EspejoTextoHUD espejo = textoCopia.gameObject.AddComponent<EspejoTextoHUD>();
        espejo.fuente = textoOriginal;
        informe.Add(copia.name + " -> copia el texto de " + textoOriginal.name);
    }

    /// <summary>La "cara" visible del panel (FaceTimer, FaceFishCount...): el hijo activo mas grande.</summary>
    private static RectTransform BuscarCara(RectTransform tile)
    {
        RectTransform mejor = null;
        foreach (Transform hijo in tile)
        {
            if (!hijo.gameObject.activeSelf || !(hijo is RectTransform rt)) continue;
            if (hijo.name.StartsWith("Face")) return rt;
            if (mejor == null || rt.sizeDelta.sqrMagnitude > mejor.sizeDelta.sqrMagnitude) mejor = rt;
        }
        return mejor;
    }

    private static TMP_Text TextoDe<T>(string campo) where T : Object
    {
        T comp = Object.FindObjectOfType<T>(true);
        if (comp == null) return null;
        SerializedProperty p = new SerializedObject(comp).FindProperty(campo);
        return p != null ? p.objectReferenceValue as TMP_Text : null;
    }

    private static Transform BuscarHijo(Transform raiz, string nombre)
    {
        foreach (Transform t in raiz.GetComponentsInChildren<Transform>(true))
            if (t.name == nombre) return t;
        return null;
    }

    /// <summary>Ruta de 'hijo' relativa a 'raiz' (para Transform.Find), o null si no es descendiente.</summary>
    private static string RutaRelativa(Transform raiz, Transform hijo)
    {
        List<string> partes = new List<string>();
        for (Transform t = hijo; t != null; t = t.parent)
        {
            if (t == raiz) { partes.Reverse(); return string.Join("/", partes); }
            partes.Add(t.name);
        }
        return null;
    }

    private static void CambiarCapa(Transform t, int capa)
    {
        t.gameObject.layer = capa;
        foreach (Transform hijo in t) CambiarCapa(hijo, capa);
    }
}
