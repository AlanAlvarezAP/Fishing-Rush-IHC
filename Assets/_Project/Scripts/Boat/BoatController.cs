using System.Collections.Generic;
using UnityEngine;
using TMPro;
using UnityEngine.Rendering;
using Unity.Netcode;

/// <summary>
/// Movimiento del bote.
/// - Celular conductor (Jugador 2, cliente): lee los botones tactiles (UIBoteInput) y manda el input
///   al servidor SOLO cuando cambia (incluido el soltar = Vector2.zero).
/// - PC (servidor): guarda el ultimo input recibido y lo aplica en su propio Update con su deltaTime,
///   asi la velocidad no depende de los FPS del celular. Publica posicion/rotacion por NetworkVariables.
/// - Resto de clientes (celular VR): solo interpolan hacia la posicion de red.
/// El movimiento solo esta habilitado durante la partida (lo controla MenuMismaEscena).
/// </summary>
public class BoatController : NetworkBehaviour
{
    [Header("Ajustes de Movimiento")]
    [SerializeField] private float moveSpeed = 8.0f;
    [SerializeField] private float turnSpeed = 40.0f;
    [SerializeField] private float syncSmoothing = 15f;

    private bool movimientoHabilitado = false;

    // Servidor: ultimo input recibido del conductor
    private Vector2 inputRemoto = Vector2.zero;

    // Cliente conductor: ultimo input enviado (para mandar solo cuando cambia)
    private Vector2 ultimoInputEnviado = Vector2.zero;

    private NetworkVariable<Vector3> netBoatPos = new NetworkVariable<Vector3>(
        Vector3.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );
    private NetworkVariable<Quaternion> netBoatRot = new NetworkVariable<Quaternion>(
        Quaternion.identity, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    private NetworkVariable<double> finInmovilNet = new NetworkVariable<double>(
        0d, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );

    private float finInmovilOffline = 0f;

    public float SegundosInmovilRestantes
    {
        get
        {
            if (IsSpawned) return Mathf.Max(0f, (float)(finInmovilNet.Value - NetworkManager.ServerTime.Time));
            return Mathf.Max(0f, finInmovilOffline - Time.time);
        }
    }

    public bool EstaInmovilizado => SegundosInmovilRestantes > 0f;

    public void Inmovilizar(float segundos)
    {
        if (IsSpawned)
        {
            if (!IsServer) return;
            finInmovilNet.Value = NetworkManager.ServerTime.Time + segundos;
        }
        else
        {
            finInmovilOffline = Time.time + segundos;
        }

        Debug.Log($"[MINA] Bote inmovilizado {segundos:0.0} s.");
    }

    public void CancelarInmovilizacion()
    {
        finInmovilOffline = 0f;
        if (IsSpawned && IsServer) finInmovilNet.Value = 0d;
    }

    [Header("Tambaleo (choque de tiburon)")]
    [Tooltip("Grados que se inclina la camara del conductor al inicio del tambaleo")]
    [SerializeField] private float amplitudTambaleo = 6f;
    [Tooltip("Grados que se inclina la vista del pescador (PC y VR). Menos que la del conductor: en VR marea")]
    [SerializeField] private float amplitudTambaleoPescador = 3f;
    [Tooltip("Velocidad del balanceo (10 = unos 1.6 balanceos por segundo)")]
    [SerializeField] private float frecuenciaTambaleo = 10f;

    [Header("Modelo del conductor (solo visual)")]
    [SerializeField] private bool mostrarModeloConductor = true;
    [Tooltip("Posicion del conductor dentro del bote (x: lado, y: altura del piso, z: adelante/atras). El timon esta en z = 0.35")]
    [SerializeField] private Vector3 posicionConductorTimon = new Vector3(0f, 0.4f, -0.2f);
    [Tooltip("Hacia donde mira el conductor (0 = hacia la proa)")]
    [SerializeField] private float rotacionYConductor = 0f;
    [Tooltip("Color del conductor, para distinguirlo del pescador")]
    [SerializeField] private Color colorConductor = new Color(0.25f, 0.5f, 0.95f, 1f);

    [Header("Etiquetas de jugador")]
    [SerializeField] private bool mostrarEtiquetas = true;
    [SerializeField] private string textoEtiquetaPescador = "P1 Pescador";
    [SerializeField] private string textoEtiquetaConductor = "P2 Conductor";
    [Tooltip("Metros sobre el centro del pescador")]
    [SerializeField] private float alturaEtiquetaPescador = 1.35f;
    [Tooltip("Metros sobre los pies del conductor")]
    [SerializeField] private float alturaEtiquetaConductor = 2.15f;
    [Tooltip("Tamano de letra (3 = letras de unos 30 cm)")]
    [SerializeField] private float tamanoEtiqueta = 3f;
    [SerializeField] private Color colorEtiquetaPescador = new Color(1f, 0.6f, 0.15f, 1f);
    [Tooltip("La etiqueta se oculta si la camara esta a menos de estos metros (vista en primera persona)")]
    [SerializeField] private float distanciaOcultarEtiqueta = 1.3f;

    private Transform etiquetaPescador;
    private Transform etiquetaConductor;
    private Transform pescadorEtiquetado;
    private float proximoIntentoEtiquetas = 0f;

    private Transform modeloConductor;
    private bool modeloConductorIntentado = false;
    private float proximoIntentoModelo = 0f;

    [Header("Direccion por inclinacion (tablet del conductor)")]
    [SerializeField] private bool usarInclinacion = true;
    [Tooltip("Inclinacion que se ignora (0.12 = unos 7 grados), para que el bote no gire solo")]
    [SerializeField] private float zonaMuertaInclinacion = 0.12f;
    [Tooltip("Inclinacion con la que gira al maximo (0.5 = unos 30 grados)")]
    [SerializeField] private float inclinacionMaxima = 0.5f;
    [Tooltip("Marcalo si el bote gira al reves de como inclinas la tablet")]
    [SerializeField] private bool invertirInclinacion = false;

    private float proximoEnvioInput = 0f;
    private bool giroPorInclinacion = false;
    private bool ultimoGiroPorInclinacionEnviado = false;
    private bool giroRemotoPorInclinacion = false;
    private Transform[] camarasPescador = new Transform[0];
    private Quaternion[] rotBasePescador = new Quaternion[0];
    private float proximaBusquedaPescador = 0f;
    private bool tambaleoPescadorAplicado = false;

    private NetworkVariable<double> finTambaleoNet = new NetworkVariable<double>(
        0d, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server
    );
    private float finTambaleoOffline = 0f;

    private Transform camaraTambaleo;
    private bool camaraBuscada = false;
    private Collider[] collidersCasco;

    public bool MovimientoHabilitado => movimientoHabilitado;

    public float SegundosTambaleoRestantes
    {
        get
        {
            if (IsSpawned) return Mathf.Max(0f, (float)(finTambaleoNet.Value - NetworkManager.ServerTime.Time));
            return Mathf.Max(0f, finTambaleoOffline - Time.time);
        }
    }

    public bool EstaTambaleando => SegundosTambaleoRestantes > 0f;

    public void Tambalear(float segundos)
    {
        if (IsSpawned)
        {
            if (!IsServer) return;
            finTambaleoNet.Value = NetworkManager.ServerTime.Time + segundos;
        }
        else
        {
            finTambaleoOffline = Time.time + segundos;
        }

        Debug.Log($"[TIBURON] Choque con el bote: tambaleo {segundos:0.0} s.");
    }

    public void CancelarTambaleo()
    {
        finTambaleoOffline = 0f;
        if (IsSpawned && IsServer) finTambaleoNet.Value = 0d;
    }

    /// <summary>
    /// </summary>
    public float DistanciaHorizontalAlCasco(Vector3 punto)
    {
        if (collidersCasco == null)
        {
            var lista = new System.Collections.Generic.List<Collider>();
            foreach (BoxCollider c in GetComponentsInChildren<BoxCollider>())
            {
                if (c.isTrigger) continue;
                if (c.GetComponentInParent<ThirdPController>() != null) continue;
                lista.Add(c);
            }
            collidersCasco = lista.ToArray();
        }

        float mejor = float.MaxValue;
        foreach (Collider c in collidersCasco)
        {
            if (c == null || !c.enabled) continue;

            Vector3 p = punto;
            p.y = c.bounds.center.y;
            Vector3 cercano = c.ClosestPoint(p);
            cercano.y = p.y;

            float d = Vector3.Distance(cercano, p);
            if (d < mejor) mejor = d;
        }

        if (mejor == float.MaxValue)
        {
            Vector3 a = punto; a.y = 0f;
            Vector3 b = transform.position; b.y = 0f;
            mejor = Vector3.Distance(a, b);
        }
        return mejor;
    }

    private readonly Dictionary<Camera, Quaternion> rotacionesGuardadas = new Dictionary<Camera, Quaternion>();

    private void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += AntesDeDibujarCamara;
        RenderPipelineManager.endCameraRendering += DespuesDeDibujarCamara;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= AntesDeDibujarCamara;
        RenderPipelineManager.endCameraRendering -= DespuesDeDibujarCamara;
    }

    private float GiroTambaleo(float amplitud)
    {
        float restante = SegundosTambaleoRestantes;
        if (restante <= 0f) return 0f;

        float fuerza = Mathf.Clamp01(restante / 1.5f);
        return amplitud * fuerza * Mathf.Sin(Time.time * frecuenciaTambaleo);
    }

    private void AntesDeDibujarCamara(ScriptableRenderContext contexto, Camera cam)
    {
        if (cam == null || CamaraActivaUtil.EnVR) return;
        if (cam.cameraType != CameraType.Game || cam.targetTexture != null) return;

        if (!camaraBuscada)
        {
            camaraBuscada = true;
            camaraTambaleo = transform.Find("BoatCamera");
        }

        bool esDelConductor = camaraTambaleo != null && cam.transform == camaraTambaleo;
        float giro = GiroTambaleo(esDelConductor ? amplitudTambaleo : amplitudTambaleoPescador);
        if (Mathf.Abs(giro) < 0.001f) return;

        Transform t = cam.transform;
        rotacionesGuardadas[cam] = t.rotation;
        t.rotation = t.rotation * Quaternion.Euler(0f, 0f, giro);
    }

    private void DespuesDeDibujarCamara(ScriptableRenderContext contexto, Camera cam)
    {
        if (cam == null) return;

        if (rotacionesGuardadas.TryGetValue(cam, out Quaternion original))
        {
            cam.transform.rotation = original;
            rotacionesGuardadas.Remove(cam);
        }
    }

    private void ActualizarModeloConductor()
    {
        if (!mostrarModeloConductor) return;

        if (modeloConductor != null)
        {
            modeloConductor.localPosition = posicionConductorTimon;
            modeloConductor.localRotation = Quaternion.Euler(0f, rotacionYConductor, 0f);
            return;
        }

        if (modeloConductorIntentado || Time.unscaledTime < proximoIntentoModelo) return;
        proximoIntentoModelo = Time.unscaledTime + 1f;

        ThirdPController pescador = FindObjectOfType<ThirdPController>();
        if (pescador == null) return;

        Animator origen = pescador.animator != null ? pescador.animator : pescador.GetComponentInChildren<Animator>(true);
        if (origen == null) return;

        modeloConductorIntentado = true;
        if (origen.transform == pescador.transform) return;

        GameObject almacen = new GameObject("AlmacenModeloConductor");
        almacen.SetActive(false);

        try
        {
            Vector3 escala = origen.transform.lossyScale;

            GameObject copia = Instantiate(origen.gameObject, almacen.transform);
            copia.name = "ModeloConductor";

            for (int pasada = 0; pasada < 4; pasada++)
            {
                Component[] componentes = copia.GetComponentsInChildren<Component>(true);
                for (int i = componentes.Length - 1; i >= 0; i--)
                {
                    Component c = componentes[i];
                    if (c == null) continue;
                    if (c is Transform || c is Animator || c is SkinnedMeshRenderer || c is MeshFilter) continue;

                    if (c is Renderer)
                    {
                        if (c.transform != copia.transform && c.gameObject.activeSelf) c.gameObject.SetActive(false);
                        continue;
                    }

                    if (c is MonoBehaviour || pasada > 0) DestroyImmediate(c);
                }
            }

            copia.transform.SetParent(transform, false);
            copia.transform.localPosition = posicionConductorTimon;
            copia.transform.localRotation = Quaternion.Euler(0f, rotacionYConductor, 0f);
            copia.transform.localScale = escala;
            copia.SetActive(true);

            Animator anim = copia.GetComponent<Animator>();
            if (anim != null)
            {
                anim.applyRootMotion = false;
                foreach (AnimatorControllerParameter p in anim.parameters)
                {
                    if (p.name == "isGrounded") anim.SetBool("isGrounded", true);
                }
            }

            MaterialPropertyBlock bloque = new MaterialPropertyBlock();
            foreach (SkinnedMeshRenderer r in copia.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                r.GetPropertyBlock(bloque);
                bloque.SetColor("_BaseColor", colorConductor);
                bloque.SetColor("_Color", colorConductor);
                r.SetPropertyBlock(bloque);
            }

            modeloConductor = copia.transform;
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[BOTE] No se pudo crear el modelo del conductor: " + e.Message);
        }
        finally
        {
            Destroy(almacen);
        }
    }

    private Transform CrearEtiqueta(string nombre, string texto, Color color)
    {
        GameObject go = new GameObject(nombre);
        go.transform.SetParent(transform, false);

        TextMeshPro tmp = go.AddComponent<TextMeshPro>();
        tmp.text = texto;
        tmp.fontSize = tamanoEtiqueta;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.enableWordWrapping = false;
        tmp.rectTransform.sizeDelta = new Vector2(6f, 1f);

        return tmp.transform;
    }

    private void ColocarEtiqueta(Transform etiqueta, Vector3 posicion, Camera cam)
    {
        if (etiqueta == null) return;

        etiqueta.position = posicion;

        bool visible = true;
        if (cam != null)
        {
            etiqueta.rotation = cam.transform.rotation;
            float d = distanciaOcultarEtiqueta;
            visible = (cam.transform.position - posicion).sqrMagnitude > d * d;
        }

        if (etiqueta.gameObject.activeSelf != visible) etiqueta.gameObject.SetActive(visible);
    }

    private void ActualizarEtiquetas()
    {
        if (!mostrarEtiquetas) return;

        if (etiquetaConductor == null && modeloConductor != null)
        {
            etiquetaConductor = CrearEtiqueta("EtiquetaConductor", textoEtiquetaConductor, colorConductor);
        }

        if (pescadorEtiquetado == null && Time.unscaledTime >= proximoIntentoEtiquetas)
        {
            proximoIntentoEtiquetas = Time.unscaledTime + 1f;
            ThirdPController pescador = FindObjectOfType<ThirdPController>();
            if (pescador != null)
            {
                pescadorEtiquetado = pescador.transform;
                if (etiquetaPescador == null)
                {
                    etiquetaPescador = CrearEtiqueta("EtiquetaPescador", textoEtiquetaPescador, colorEtiquetaPescador);
                }
            }
        }

        Camera cam = CamaraActivaUtil.Buscar();

        if (modeloConductor != null)
        {
            ColocarEtiqueta(etiquetaConductor, modeloConductor.position + Vector3.up * alturaEtiquetaConductor, cam);
        }
        if (pescadorEtiquetado != null)
        {
            ColocarEtiqueta(etiquetaPescador, pescadorEtiquetado.position + Vector3.up * alturaEtiquetaPescador, cam);
        }
    }

    private void LateUpdate()
    {
        ActualizarModeloConductor();
        ActualizarEtiquetas();

        bool enVR = CamaraActivaUtil.EnVR;
        float giro = enVR ? GiroTambaleo(amplitudTambaleoPescador) : 0f;
        bool activo = Mathf.Abs(giro) > 0.001f;

        if (enVR && !activo && !tambaleoPescadorAplicado && Time.unscaledTime >= proximaBusquedaPescador)
        {
            proximaBusquedaPescador = Time.unscaledTime + 1f;

            var lista = new List<Transform>();
            foreach (ThirdPController pc in FindObjectsOfType<ThirdPController>())
            {
                Transform offset = pc.transform.Find("CameraOffset");
                if (offset != null) lista.Add(offset);
            }

            camarasPescador = lista.ToArray();
            rotBasePescador = new Quaternion[camarasPescador.Length];
            for (int i = 0; i < camarasPescador.Length; i++) rotBasePescador[i] = camarasPescador[i].localRotation;
        }

        if (activo)
        {
            Quaternion giroPescador = Quaternion.Euler(0f, 0f, giro);
            for (int i = 0; i < camarasPescador.Length; i++)
            {
                if (camarasPescador[i] != null) camarasPescador[i].localRotation = rotBasePescador[i] * giroPescador;
            }
            tambaleoPescadorAplicado = true;
        }
        else if (tambaleoPescadorAplicado)
        {
            for (int i = 0; i < camarasPescador.Length; i++)
            {
                if (camarasPescador[i] != null) camarasPescador[i].localRotation = rotBasePescador[i];
            }
            tambaleoPescadorAplicado = false;
        }
    }

    /// <summary>Habilita o bloquea el movimiento del bote (menu / partida).</summary>
    public void SetMovimientoHabilitado(bool habilitado)
    {
        movimientoHabilitado = habilitado;
        if (!habilitado) inputRemoto = Vector2.zero;
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        if (IsServer)
        {
            netBoatPos.Value = transform.position;
            netBoatRot.Value = transform.rotation;
        }
        else
        {
            transform.position = netBoatPos.Value;
            transform.rotation = netBoatRot.Value;
        }
    }

    private void Update()
    {
        var nm = NetworkManager.Singleton;
        bool offline = nm == null || !nm.IsListening;

        // Celular conductor: envia su input al servidor cuando cambia
        if (!offline && !IsServer && IsSpawned && ConfigJugador.RolActual == TipoJugador.Jugador2_ConductorTablet)
        {
            // Partida en pausa por desconexion: se manda input cero (el bote no debe moverse)
            Vector2 inputTablet = NetworkManagerUI.ControlesBloqueadosPorRed ? Vector2.zero : ReadInput();
            bool cambio = (inputTablet - ultimoInputEnviado).sqrMagnitude > 0.0001f || giroPorInclinacion != ultimoGiroPorInclinacionEnviado;
            if (cambio && Time.unscaledTime >= proximoEnvioInput)
            {
                proximoEnvioInput = Time.unscaledTime + 0.06f;
                ultimoInputEnviado = inputTablet;
                ultimoGiroPorInclinacionEnviado = giroPorInclinacion;
                EnviarInputBoteServerRpc(inputTablet, giroPorInclinacion);
            }
        }

        if (IsServer || offline)
        {
            // Tablet que perdio la red: sin red cuenta como "offline" (modo pruebas) y movia el bote
            // con el tactil local. Mientras se reconecta, el bote no se mueve.
            bool sinControl = offline && NetworkManagerUI.ConexionPerdida;

            if (movimientoHabilitado && !EstaInmovilizado && !sinControl)
            {
                // Input del conductor remoto; sin red (pruebas) se usa el tactil local
                bool remoto = inputRemoto.sqrMagnitude > 0.0001f;
                Vector2 input = remoto ? inputRemoto : ReadInput();
                Vector3 posicionPrevia = transform.position;
                ApplyMovement(input);

                if (RegistroPartida.Activo)
                {
                    Vector3 paso = transform.position - posicionPrevia;
                    paso.y = 0f;
                    bool girando = Mathf.Abs(input.x) > 0.1f;
                    bool conInput = girando || Mathf.Abs(input.y) > 0.1f;
                    bool inclinacion = remoto ? giroRemotoPorInclinacion : giroPorInclinacion;
                    RegistroPartida.Bote(paso.magnitude, Time.deltaTime, conInput, girando, inclinacion);
                }
            }

            if (!offline && IsSpawned)
            {
                netBoatPos.Value = transform.position;
                netBoatRot.Value = transform.rotation;
            }
        }
        else if (IsSpawned)
        {
            float t = Time.deltaTime * syncSmoothing;
            transform.position = Vector3.Lerp(transform.position, netBoatPos.Value, t);
            transform.rotation = Quaternion.Slerp(transform.rotation, netBoatRot.Value, t);
        }
    }

    private Vector2 ReadInput()
    {
        Vector2 pads = Vector2.zero;
        if (UIBoteInput.InputTactil.sqrMagnitude > 0.01f)
        {
            pads = UIBoteInput.InputTactil.normalized;
        }

        float giro = pads.x;
        giroPorInclinacion = false;
        if (Mathf.Abs(pads.x) < 0.1f)
        {
            giro = LeerInclinacion();
            giroPorInclinacion = Mathf.Abs(giro) > 0.1f;
        }

        return new Vector2(giro, pads.y);
    }

    private float LeerInclinacion()
    {
        if (!usarInclinacion) return 0f;
        if (ConfigJugador.RolActual != TipoJugador.Jugador2_ConductorTablet) return 0f;
        if (!SystemInfo.supportsAccelerometer) return 0f;

        float x = Input.acceleration.x;
        if (invertirInclinacion) x = -x;

        float magnitud = Mathf.Abs(x);
        if (magnitud <= zonaMuertaInclinacion) return 0f;

        float rango = Mathf.Max(0.05f, inclinacionMaxima - zonaMuertaInclinacion);
        float valor = Mathf.Clamp01((magnitud - zonaMuertaInclinacion) / rango) * Mathf.Sign(x);

        return Mathf.Round(valor * 20f) / 20f;
    }

    private void ApplyMovement(Vector2 input)
    {
        bool seMovio = false;

        if (Mathf.Abs(input.y) > 0.1f)
        {
            Vector3 previa = transform.position;
            Vector3 nueva = previa + transform.forward * input.y * moveSpeed * Time.deltaTime;

            // El bote se mueve por transform (no por fisica), asi que un collider no lo frena:
            // la zona del tutorial del pescador se bloquea aqui. Solo se impide ENTRAR; si ya
            // estaba dentro puede salir.
            // Igual con la zona permitida (pasillo del tutorial del conductor): no puede SALIR
            bool libre = !DentroZonaBloqueada(nueva) || DentroZonaBloqueada(previa);
            bool dentro = DentroZonaPermitida(nueva) || !DentroZonaPermitida(previa);
            if (libre && dentro)
            {
                transform.position = nueva;
                seMovio = true;
            }
        }

        if (Mathf.Abs(input.x) > 0.1f)
        {
            transform.Rotate(Vector3.up, input.x * turnSpeed * Time.deltaTime);
            seMovio = true;
        }

        // IMPORTANTE: el jugador (hijo del bote) usa CharacterController, que guarda su propia
        // posicion interna en el motor de fisica y NO se entera cuando se mueve el padre por
        // transform. Sin esto, en su siguiente Move() vuelve a su posicion vieja en el mundo:
        // se "queda en su sitio", la cubierta lo arrastra y puede atravesar el bote y caerse.
        // SyncTransforms actualiza esa posicion interna para que viaje con el bote.
        if (seMovio) Physics.SyncTransforms();
    }

    // ---------------- ZONA BLOQUEADA (tutorial del pescador) ----------------
    [Header("Zona bloqueada (tutorial del pescador)")]
    [Tooltip("Metros extra alrededor de la zona: el casco no es un punto, asi la punta no se mete")]
    public float margenZonaBloqueada = 3f;

    private bool hayZonaBloqueada = false;
    private Bounds zonaBloqueada;

    /// <summary>Solo el servidor (o sin red) mueve el bote. null = sin zona bloqueada.</summary>
    public void SetZonaBloqueada(BoxCollider zona)
    {
        hayZonaBloqueada = zona != null;
        if (!hayZonaBloqueada) return;

        // Se calcula a mano (y no con collider.bounds) porque bounds vale cero si el objeto esta apagado
        Transform t = zona.transform;
        Vector3 centro = t.TransformPoint(zona.center);
        Vector3 tam = Vector3.Scale(zona.size, t.lossyScale);
        tam = new Vector3(Mathf.Abs(tam.x), Mathf.Abs(tam.y), Mathf.Abs(tam.z));
        zonaBloqueada = new Bounds(centro, tam);
        zonaBloqueada.Expand(new Vector3(margenZonaBloqueada * 2f, 0f, margenZonaBloqueada * 2f));
    }

    private bool DentroZonaBloqueada(Vector3 p)
    {
        if (!hayZonaBloqueada) return false;
        // Solo cuenta el plano horizontal (la altura del bote no importa)
        return p.x >= zonaBloqueada.min.x && p.x <= zonaBloqueada.max.x &&
               p.z >= zonaBloqueada.min.z && p.z <= zonaBloqueada.max.z;
    }

    // ---------------- ZONA PERMITIDA (tutorial del conductor) ----------------
    [Header("Zona permitida (tutorial del conductor)")]
    [Tooltip("Metros que se achica la zona: el casco no es un punto, asi la punta no sale")]
    public float margenZonaPermitida = 2f;

    private bool hayZonaPermitida = false;
    private Bounds zonaPermitida;

    /// <summary>
    /// Solo el servidor (o sin red). El bote no puede salir de esta caja (plano horizontal).
    /// null = sin limite. Si el bote ya estaba fuera, puede moverse hasta entrar.
    /// </summary>
    public void SetZonaPermitida(BoxCollider zona)
    {
        hayZonaPermitida = zona != null;
        if (!hayZonaPermitida) return;

        Transform t = zona.transform;
        Vector3 centro = t.TransformPoint(zona.center);
        Vector3 tam = Vector3.Scale(zona.size, t.lossyScale);
        tam = new Vector3(Mathf.Abs(tam.x), Mathf.Abs(tam.y), Mathf.Abs(tam.z));
        tam.x = Mathf.Max(0.5f, tam.x - margenZonaPermitida * 2f);
        tam.z = Mathf.Max(0.5f, tam.z - margenZonaPermitida * 2f);
        zonaPermitida = new Bounds(centro, tam);
    }

    private bool DentroZonaPermitida(Vector3 p)
    {
        if (!hayZonaPermitida) return true;
        return p.x >= zonaPermitida.min.x && p.x <= zonaPermitida.max.x &&
               p.z >= zonaPermitida.min.z && p.z <= zonaPermitida.max.z;
    }

    /// <summary>Input que esta dando el conductor en ESTE dispositivo (botones + inclinacion).
    /// Lo usa el tutorial del conductor para saber que movimientos hizo.</summary>
    public Vector2 LeerInputConductor()
    {
        return ReadInput();
    }

    /// <summary>Servidor: olvida el ultimo input del conductor (se desconecto: el bote no debe seguir solo).</summary>
    public void DetenerInputRemoto()
    {
        inputRemoto = Vector2.zero;
        giroRemotoPorInclinacion = false;
    }

    /// <summary>
    /// Servidor: tras una pausa por desconexion, la inmovilizacion (mina) y el tambaleo (tiburon)
    /// que estaban en curso siguen con el tiempo que les quedaba (usan la hora de la red, que no se pausa).
    /// </summary>
    public void AplazarEfectos(double segundos)
    {
        if (!IsSpawned || !IsServer || segundos <= 0d) return;
        double ahora = NetworkManager.ServerTime.Time;
        if (finInmovilNet.Value > ahora) finInmovilNet.Value += segundos;
        if (finTambaleoNet.Value > ahora) finTambaleoNet.Value += segundos;
    }

    public void SnapTo(Vector3 pos, Quaternion rot)
    {
        inputRemoto = Vector2.zero;
        CancelarInmovilizacion();
        CancelarTambaleo();
        transform.SetPositionAndRotation(pos, rot);
        Physics.SyncTransforms();
        if (IsServer && IsSpawned) { netBoatPos.Value = pos; netBoatRot.Value = rot; }
    }

    [ServerRpc(RequireOwnership = false)]
    private void EnviarInputBoteServerRpc(Vector2 input, bool porInclinacion)
    {
        // Partida en pausa por desconexion: se ignora (si no, al reanudar seguiria con este input)
        if (Time.timeScale <= 0f) { inputRemoto = Vector2.zero; return; }

        inputRemoto = Vector2.ClampMagnitude(input, 1f);
        giroRemotoPorInclinacion = porInclinacion;
    }
}
