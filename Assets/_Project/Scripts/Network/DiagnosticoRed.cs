using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Diagnostico de red (solo escribe en la consola / log, no cambia nada del juego).
///
/// Cuando Netcode no logra crear un objeto al conectarse ("NetworkPrefab hash was not found",
/// "Failed to spawn NetworkObject for Hash ...", "Failed to create object locally"), su mensaje solo
/// trae un numero (hash). Aqui se escucha ese mensaje y se escribe justo debajo QUE objeto es ese hash
/// en este dispositivo: nombre, ruta, si esta activo y en que escena (o que no existe).
/// Ademas la PC escribe, cada vez que se conecta un celular, la lista de objetos de la escena que le
/// va a sincronizar (hash -> nombre), para comparar.
/// Se activa solo (no hay que ponerlo en ningun objeto).
/// </summary>
public static class DiagnosticoRed
{
    private static readonly Regex HashRegex = new Regex(
        @"(?:soft synchronization failure for Hash:|Failed to spawn NetworkObject for Hash|globalObjectIdHash=)\s*(\d+)",
        RegexOptions.IgnoreCase);

    private static bool escribiendo = false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Iniciar()
    {
        Application.logMessageReceived -= AlRecibirLog;
        Application.logMessageReceived += AlRecibirLog;
    }

    private static void AlRecibirLog(string mensaje, string pila, LogType tipo)
    {
        if (escribiendo || (tipo != LogType.Error && tipo != LogType.Warning && tipo != LogType.Exception)) return;

        Match m = HashRegex.Match(mensaje);
        if (!m.Success || !uint.TryParse(m.Groups[1].Value, out uint hash)) return;

        escribiendo = true;
        try
        {
            Debug.LogWarning($"[RED][DIAG] Hash {hash} en este dispositivo: {DescribirHash(hash)}");
        }
        finally
        {
            escribiendo = false;
        }
    }

    /// <summary>Que objeto(s) de este dispositivo tienen ese hash (activos o no).</summary>
    public static string DescribirHash(uint hash)
    {
        var encontrados = new List<string>();
        foreach (NetworkObject no in Resources.FindObjectsOfTypeAll<NetworkObject>())
        {
            if (no == null || no.PrefabIdHash != hash) continue;
            Scene escena = no.gameObject.scene;
            if (!escena.IsValid()) { encontrados.Add($"'{no.name}' (prefab, no esta en la escena)"); continue; }
            encontrados.Add($"'{Ruta(no.transform)}' activo={no.gameObject.activeInHierarchy} escena={escena.name}");
        }
        return encontrados.Count > 0 ? string.Join(" | ", encontrados) : "NO EXISTE ningun objeto con ese hash";
    }

    /// <summary>PC: objetos de la escena que se sincronizan a los celulares (hash -> nombre).</summary>
    public static void EscribirObjetosDeEscenaServidor(ulong clienteId)
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsServer || nm.SpawnManager == null) return;

        var sb = new StringBuilder($"[RED][DIAG] Objetos de escena que se sincronizan al cliente {clienteId}: ");
        foreach (NetworkObject no in nm.SpawnManager.SpawnedObjectsList)
        {
            if (no == null || no.IsSceneObject != true) continue;
            sb.Append($"{no.PrefabIdHash}={no.name}; ");
        }
        Debug.Log(sb.ToString());
    }

    private static string Ruta(Transform t)
    {
        string ruta = t.name;
        for (Transform p = t.parent; p != null; p = p.parent) ruta = p.name + "/" + ruta;
        return ruta;
    }
}
