using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;

public class NetworkManagerUI : MonoBehaviour
{
    [Header("Gestion de Menu")]
    [SerializeField] private MenuMismaEscena menuMismaEscena;

    [Header("Botones de Red")]
    [SerializeField] private Button serverBtn;
    [SerializeField] private Button hostBtn;
    [SerializeField] private Button clientBtn;

    [Header("Contenedores de UI (Canvases)")]
    [SerializeField] private GameObject uiContainer;
    [SerializeField] private GameObject hudContainer;
 
    [Header("Configuracion de Red")]
    [SerializeField] private string pcIPAddress = "127.0.0.1";
    [SerializeField] private ushort port = 7777;

    [Header("Tiempos de conexion (Unity Transport)")]
    // (nombres nuevos a proposito: asi toman estos valores y no los 5000/1000 guardados en la escena)
    [Tooltip("Sin recibir nada en este tiempo se da la conexion por perdida. 3000 = 3 s. " +
             "Menos de 2000 no conviene: un bajon normal del wifi del celular ya contaria como desconexion")]
    [SerializeField] private int msParaDarPorDesconectado = 3000;
    [Tooltip("Cada cuanto se manda un latido si no hay otros mensajes (bastante menor que el de desconexion)")]
    [SerializeField] private int msEntreLatidos = 500;
    [Tooltip("Espera de cada intento de conexion (antes 10000)")]
    [SerializeField] private int connectTimeoutMS = 1000;
    [Tooltip("Intentos por cada reconexion: 10 x 1 s = unos 10 s, luego se vuelve a empezar (antes 60 x 10 s = 10 min)")]
    [SerializeField] private int maxConnectAttempts = 10;

    [Header("Reconexion (celulares)")]
    [Tooltip("Segundos entre intentos de reconexion cuando el celular pierde la conexion con la PC")]
    [SerializeField] private float segundosEntreReintentos = 3f;
    [Tooltip("Celular que perdio la conexion: apenas la PC vuelve a responder, se reinicia la app sola " +
             "(igual que cerrarla y abrirla), asi se sincroniza desde cero con el estado actual de la partida")]
    [SerializeField] private bool reiniciarAppAlReconectar = true;
    private bool reiniciando = false;

    private bool modoCliente = false;
    private Coroutine rutinaReconexion;
    private bool estuvoConectado = false; // este celular llego a conectarse con la PC (en esta carga de escena)

    /// <summary>
    /// Celular: perdio una conexion que ya tenia y aun no vuelve a conectarse. Mientras sea true,
    /// los controles locales (bote, cana) no hacen nada. static: sobrevive a la recarga de escena.
    /// </summary>
    public static bool ConexionPerdida { get; private set; } = false;

    /// <summary>Sin control: partida en pausa por desconexion (timeScale 0) o este celular sin red.</summary>
    public static bool ControlesBloqueadosPorRed => ConexionPerdida || Time.timeScale <= 0f;

    private void Awake()
    {
        if (uiContainer != null) uiContainer.SetActive(true);
        if (hudContainer != null) hudContainer.SetActive(false);

        if (serverBtn != null)
        {
            serverBtn.onClick.AddListener(() => StartServerMode());
        }
 
        if (hostBtn != null)
        {
            hostBtn.onClick.AddListener(() =>
            {
                SetTransportAsServer();
                NetworkManager.Singleton.StartHost();
                ShowGameHUD();
            });
        }
 
        if (clientBtn != null)
        {
            clientBtn.onClick.AddListener(() => StartClientMode());
        }
    }

    private IEnumerator Start()
    {
        UnlockCursor();
#if UNITY_ANDROID
        yield return new WaitForSeconds(2.5f);

        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsClient)
        {
            StartClientMode();
        }
#else
        yield return new WaitForSeconds(0.2f);

        if (NetworkManager.Singleton != null && !NetworkManager.Singleton.IsServer)
        {
            StartServerMode();
        }
#endif
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            UnlockCursor();
        }
    }

    /// <summary>
    /// Donde corren las corrutinas de reconexion. ShowGameHUD apaga el objeto de esta UI, y en un
    /// objeto apagado no se pueden iniciar corrutinas (ni corre Update): se usan las del
    /// NetworkManager, que siempre esta activo.
    /// </summary>
    private MonoBehaviour Ejecutor
    {
        get
        {
            var nm = NetworkManager.Singleton;
            if (nm != null && nm.isActiveAndEnabled) return nm;
            return this;
        }
    }

    private void IniciarReconexion()
    {
        if (rutinaReconexion == null) rutinaReconexion = Ejecutor.StartCoroutine(ReconectarRutina());
    }

    /// <summary>
    /// Respaldo, cada segundo: si el celular quedo sin conexion y sin ningun intento en marcha
    /// (algun fallo en el que Netcode no aviso), se vuelve a intentar. Asi nunca se queda "muerto".
    /// </summary>
    private IEnumerator VigilarConexionRutina()
    {
        var espera = new WaitForSecondsRealtime(1f);
        while (true)
        {
            yield return espera;

            var nm = NetworkManager.Singleton;
            if (rutinaReconexion != null || nm == null || nm.IsServer || nm.ShutdownInProgress || nm.IsListening) continue;

            Debug.Log("[RED] Sin conexion y sin intento en curso: se reintenta.");
            IniciarReconexion();
        }
    }

    private void StartServerMode()
    {
        SetTransportAsServer();
        NetworkManager.Singleton.StartServer();
        ShowGameHUD();
        Debug.Log("[RED] Servidor iniciado automaticamente en PC.");
    }

    private void StartClientMode()
    {
        if (!modoCliente)
        {
            modoCliente = true;
            // Se avisa tanto si se cae una conexion establecida como si falla el intento de conectar
            NetworkManager.Singleton.OnClientDisconnectCallback += OnDesconectadoDelServidor;
            NetworkManager.Singleton.OnClientConnectedCallback += OnConectadoAlServidor;
            NetworkManager.Singleton.NetworkConfig.NetworkTransport.OnTransportEvent += AlEventoTransporte;
            Ejecutor.StartCoroutine(VigilarConexionRutina());
        }

        SetTransportAsClient();
        bool inicio = NetworkManager.Singleton.StartClient();
        ShowGameHUD();

        if (inicio)
        {
            Debug.Log("[RED] Conectando como Cliente desde Celular.");
        }
        else
        {
            // Ej. el wifi aun esta apagado: StartClient falla al instante y Netcode NO avisa
            // con OnClientDisconnectCallback, asi que hay que volver a intentarlo desde aqui
            Debug.LogWarning("[RED] No se pudo iniciar la conexion (sin red?). Se reintenta...");
            IniciarReconexion();
        }
    }

    private void OnDestroy()
    {
        if (modoCliente && NetworkManager.Singleton != null)
        {
            NetworkManager.Singleton.OnClientDisconnectCallback -= OnDesconectadoDelServidor;
            NetworkManager.Singleton.OnClientConnectedCallback -= OnConectadoAlServidor;
            if (NetworkManager.Singleton.NetworkConfig != null && NetworkManager.Singleton.NetworkConfig.NetworkTransport != null)
                NetworkManager.Singleton.NetworkConfig.NetworkTransport.OnTransportEvent -= AlEventoTransporte;
        }
    }

    // ---------------- REINICIO DE LA APP AL RECONECTAR (solo celulares) ----------------
    // Reconectarse dentro de la misma app falla al sincronizar los objetos de la escena, pero al
    // cerrar y abrir la app si funciona. Asi que: el celular se queda congelado con "Reconectando..."
    // mientras no hay red, y en cuanto la PC responde (el transporte se conecta), la app se reinicia
    // sola y se conecta desde cero; la PC le manda el estado actual (partida, pausa, game over...).
    private void AlEventoTransporte(NetworkEvent tipo, ulong clientId, ArraySegment<byte> datos, float hora)
    {
        if (tipo != NetworkEvent.Connect || !ConexionPerdida || !reiniciarAppAlReconectar || reiniciando) return;

        reiniciando = true;
        Debug.Log("[RED] La PC respondio de nuevo: se reinicia la app para sincronizar desde cero.");
        Ejecutor.StartCoroutine(ReiniciarRutina());
    }

    private IEnumerator ReiniciarRutina()
    {
        yield return null; // que Netcode termine de procesar el evento de este frame
        if (!ReiniciarAplicacion())
        {
            // No se pudo (editor o error): se sigue con la reconexion normal dentro de la app
            reiniciando = false;
        }
    }

    /// <summary>
    /// Android: abre de nuevo la app (nueva tarea) y cierra el proceso actual, como cerrarla y abrirla.
    /// Devuelve false si no se pudo (por ejemplo en el editor).
    /// </summary>
    private static bool ReiniciarAplicacion()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var actividad = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var gestor = actividad.Call<AndroidJavaObject>("getPackageManager"))
            using (var intent = gestor.Call<AndroidJavaObject>("getLaunchIntentForPackage", actividad.Call<string>("getPackageName")))
            {
                const int FLAG_ACTIVITY_NEW_TASK = 0x10000000;
                const int FLAG_ACTIVITY_CLEAR_TASK = 0x00008000;
                using (intent.Call<AndroidJavaObject>("addFlags", FLAG_ACTIVITY_NEW_TASK | FLAG_ACTIVITY_CLEAR_TASK)) { }

                actividad.Call("startActivity", intent);
                actividad.Call("finish");
            }

            using (var proceso = new AndroidJavaClass("android.os.Process"))
            {
                proceso.CallStatic("killProcess", proceso.CallStatic<int>("myPid"));
            }
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[RED] No se pudo reiniciar la app: " + e.Message);
            return false;
        }
#else
        Debug.LogWarning("[RED] (Editor) Aqui el celular reiniciaria la app; en el editor se sigue reconectando sin reiniciar.");
        return false;
#endif
    }

    private void OnConectadoAlServidor(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || nm.IsServer || clientId != nm.LocalClientId) return;
        estuvoConectado = true;
        ConexionPerdida = false;
    }

    // ---------------- RECONEXION AUTOMATICA (solo celulares) ----------------
    // Si el celular pierde la conexion con la PC (o la PC aun no estaba lista), reintenta solo.
    // Al reconectarse, MenuMismaEscena y el resto de NetworkBehaviours toman el estado actual de la PC.
    private void OnDesconectadoDelServidor(ulong clientId)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || nm.IsServer) return;
        if (clientId != nm.LocalClientId && clientId != NetworkManager.ServerClientId) return;

        if (rutinaReconexion != null) return;

        if (estuvoConectado)
        {
            // Se reconecta EN EL MISMO LUGAR (sin recargar la escena): la pantalla se queda como
            // estaba, con los controles bloqueados y el aviso "Reconectando...", hasta que vuelve la red.
            // Al reconectarse, la PC le manda el estado actual (partida, pausa, game over...).
            ConexionPerdida = true;
            Debug.Log("[RED] Se perdio la conexion con la PC. Reconectando...");
        }
        else
        {
            Debug.Log("[RED] No se pudo conectar con la PC. Reintentando...");
        }

        IniciarReconexion();
    }

    private IEnumerator ReconectarRutina()
    {
        var nm = NetworkManager.Singleton;

        // Espera a que Netcode termine de cerrar la conexion anterior
        while (nm != null && (nm.ShutdownInProgress || nm.IsListening))
        {
            if (!nm.ShutdownInProgress && nm.IsListening) nm.Shutdown();
            yield return null;
        }

        yield return new WaitForSecondsRealtime(segundosEntreReintentos);

        rutinaReconexion = null;
        if (nm != null && !nm.IsListening)
        {
            StartClientMode();
        }
    }

    public void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void ShowGameHUD()
    {
        if (uiContainer != null)
        {
            uiContainer.SetActive(false);
        }

        if (hudContainer != null)
        {
            hudContainer.SetActive(true);
        }

        //if (menuMismaEscena != null)
        //{
        //    menuMismaEscena.EmpezarJuego();
        //}
    }
 
    /// <summary>Los mismos tiempos en la PC y en los celulares (se aplican antes de conectar).</summary>
    private void AplicarTiempos(UnityTransport transport)
    {
        transport.DisconnectTimeoutMS = msParaDarPorDesconectado;
        transport.HeartbeatTimeoutMS = Mathf.Min(msEntreLatidos, msParaDarPorDesconectado / 3);
        transport.ConnectTimeoutMS = connectTimeoutMS;
        transport.MaxConnectAttempts = maxConnectAttempts;
    }

    private void SetTransportAsServer()
    {
        var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
        if (transport != null)
        {
            AplicarTiempos(transport);
            transport.SetConnectionData(pcIPAddress, port, "0.0.0.0");
        }
    }
 
    private void SetTransportAsClient()
    {
        var transport = NetworkManager.Singleton.GetComponent<UnityTransport>();
        if (transport != null)
        {
            Debug.Log("[NETCODE_TEST] Conectando a IP: " + pcIPAddress + " en puerto: " + port);
            AplicarTiempos(transport);
            transport.SetConnectionData(pcIPAddress, port);
        }
    }
}