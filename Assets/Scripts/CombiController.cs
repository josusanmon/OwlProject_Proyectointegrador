using UnityEngine;
using UnityEngine.InputSystem;
using System.IO.Ports;

/// <summary>
/// Control arcade de la combi con teclado y control Arduino (puerto serie).
///
/// - Aceleracion suave: arranca con fuerza y se suaviza cerca de la velocidad maxima.
/// - Al soltar el acelerador la combi rueda y se detiene poco a poco (inercia).
/// - Volante virtual: el giro sube y baja de forma gradual, sin cambios bruscos.
/// - Derrape tipo Mario Kart con Shift (teclado) o boton A (Arduino).
/// - Turbo de derrape: mientras mas tiempo derrapas, mas fuerte el turbo al soltar
///   (nivel 1 azul, nivel 2 naranja, nivel 3 rojo).
/// - Freno de mano con Espacio (teclado) o boton B (Arduino).
/// - Expone velocidad, volante, derrape y turbo para HUD, camara y efectos.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public class CombiController : MonoBehaviour
{
    [Header("Velocidad")]
    [Tooltip("Velocidad maxima hacia adelante (m/s). 15 m/s = 54 km/h")]
    public float velocidad = 15f;
    [Tooltip("Velocidad maxima en reversa (m/s)")]
    public float velocidadReversa = 4f;

    [Header("Aceleracion (m/s por segundo)")]
    [Tooltip("Fuerza al acelerar. Se reduce un poco al acercarse a la velocidad maxima")]
    public float aceleracion = 7f;
    [Tooltip("Al pulsar la tecla contraria a la que te mueves")]
    public float frenado = 12f;
    public float frenoDeMano = 18f;
    [Tooltip("Frenado constante al soltar el acelerador. Mas bajo = rueda mas tiempo")]
    public float desaceleracion = 1f;
    [Tooltip("Frenado extra que crece con la velocidad al soltar el acelerador. Mas bajo = rueda mas")]
    public float resistencia = 0.12f;

    [Header("Giro")]
    [Tooltip("Grados por segundo a volante completo")]
    public float velocidadGiro = 75f;
    [Tooltip("Velocidad (m/s) a partir de la cual el giro es completo. Parada no gira")]
    public float velocidadGiroCompleto = 6f;
    [Tooltip("Que tan rapido gira el volante al pulsar A/D. Mas bajo = giro mas suave")]
    public float respuestaVolante = 3f;
    [Tooltip("Que tan rapido regresa el volante al centro al soltar A/D")]
    public float retornoVolante = 4f;

    [Header("Agarre lateral (mas alto = menos derrape)")]
    public float agarreNormal = 12f;
    public float agarreDerrape = 2f;
    [Tooltip("Que tan rapido cambia entre agarre normal y de derrape")]
    public float cambioAgarre = 12f;
    [Range(0f, 1f), Tooltip("Parte de la velocidad lateral perdida que se devuelve como avance")]
    public float conservarVelocidad = 0.7f;

    [Header("Derrape")]
    [Tooltip("Velocidad minima (m/s) para poder empezar a derrapar")]
    public float velocidadMinimaDerrape = 7f;
    [Range(0.1f, 1f), Tooltip("Giro cuando mueves el volante en contra del derrape (curva abierta)")]
    public float giroDerrapeAbierto = 0.5f;
    [Range(1f, 2f), Tooltip("Giro cuando mueves el volante hacia dentro del derrape (curva cerrada)")]
    public float giroDerrapeCerrado = 1.4f;

    [Header("Turbo de derrape (tipo Mario Kart)")]
    public bool turboDerrape = true;
    [Tooltip("Segundos de derrape para llegar al nivel 1 (azul), 2 (naranja) y 3 (rojo)")]
    public float[] tiempoCarga = { 0.8f, 1.6f, 2.6f };
    [Tooltip("Segundos que dura el turbo de cada nivel")]
    public float[] duracionTurbo = { 0.7f, 1.1f, 1.6f };
    [Tooltip("Velocidad maxima durante el turbo = velocidad x este numero")]
    public float[] multiplicadorTurbo = { 1.2f, 1.3f, 1.45f };
    [Tooltip("Que tan fuerte es el empujon del turbo (m/s por segundo)")]
    public float aceleracionTurbo = 40f;
    [Tooltip("Que tan rapido baja la velocidad cuando termina el turbo (m/s por segundo)")]
    public float caidaTurbo = 6f;
    [Tooltip("Al empezar el turbo, la parte de enfrente se levanta un poco (caballito)")]
    public bool caballitoAlTurbo = true;

    [Header("Suavidad (contra tirones)")]
    [Tooltip("Quita la friccion con el suelo para que no se atore ni brinque al girar o derrapar")]
    public bool sinFriccion = true;
    [Tooltip("Gira con velocidad angular (mas suave). Si lo desmarcas usa el metodo anterior")]
    public bool girarConVelocidadAngular = true;

    [Header("Direccion del frente (eje local)")]
    // Largo de la combi: prueba (0,0,1) o (0,0,-1)
    public Vector3 ejeFrente = new Vector3(0f, 0f, 1f);

    [Header("Control Arduino")]
    public bool usarArduino = true;
    [Tooltip("Puerto que aparece en Arduino IDE > Herramientas > Puerto (ej. COM3)")]
    public string puerto = "COM9";
    public int baudios = 115200;

    /// <summary>Velocidad hacia adelante en km/h (negativa en reversa).</summary>
    public float VelocidadKmh => velocidadAdelante * 3.6f;

    /// <summary>0..1 respecto a la velocidad maxima, util para camara/HUD.</summary>
    public float VelocidadNormalizada => Mathf.Clamp01(Mathf.Abs(velocidadAdelante) / Mathf.Max(0.01f, velocidad));

    /// <summary>Velocidad hacia adelante en m/s (negativa en reversa).</summary>
    public float VelocidadAdelante => velocidadAdelante;

    /// <summary>Entrada del acelerador: 1 = W, -1 = S, 0 = nada.</summary>
    public float Avance => avance;

    /// <summary>Freno de mano (Espacio / boton B) presionado.</summary>
    public bool FrenoDeMano => freno;

    /// <summary>True si la combi esta frenando (para las luces de freno).</summary>
    public bool Frenando => freno
        || (avance < 0f && velocidadAdelante > 0.5f)
        || (avance > 0f && velocidadAdelante < -0.5f);

    /// <summary>True mientras la combi esta derrapando.</summary>
    public bool Derrapando => derrapando;

    /// <summary>Lado del derrape: -1 izquierda, 1 derecha (0 si no derrapa).</summary>
    public float DireccionDerrape => derrapando ? direccionDerrape : 0f;

    /// <summary>Posicion del volante virtual: -1 izquierda, 1 derecha.</summary>
    public float Volante => giroSuave;

    /// <summary>Nivel de carga del turbo mientras derrapas: 0 nada, 1 azul, 2 naranja, 3 rojo.</summary>
    public int NivelCargaDerrape => derrapando ? nivelCarga : 0;

    /// <summary>Segundos que lleva cargando el derrape actual.</summary>
    public float CargaDerrape => derrapando ? cargaDerrape : 0f;

    /// <summary>True mientras el turbo esta encendido.</summary>
    public bool TurboActivo => tiempoTurbo > 0f;

    /// <summary>Nivel del turbo encendido: 0 si no hay turbo, 1 azul, 2 naranja, 3 rojo.</summary>
    public int NivelTurboActivo => tiempoTurbo > 0f ? nivelTurbo : 0;

    Rigidbody rb;
    float avance;        // 1 = W, -1 = S
    float giro;          // -1 = A, 1 = D (entrada directa)
    bool freno;          // Espacio / B
    bool derrape;        // Shift / A (Arduino)
    float velocidadAdelante;

    float giroSuave;     // volante virtual
    bool derrapando;
    float direccionDerrape;
    float agarreActual;

    float cargaDerrape;  // segundos cargando el derrape
    int nivelCarga;      // 0..3
    float tiempoTurbo;   // segundos de turbo que quedan
    int nivelTurbo;      // nivel del turbo encendido

    // --- Arduino ---
    SerialPort sp;
    int estadoArduino;  // bits: 1=arriba 2=izq 4=abajo 8=der 16=B 32=A

    /// <summary>Boton A del control (se usa para derrapar).</summary>
    public bool BotonA => (estadoArduino & 32) != 0;

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        // La combi solo puede girar sobre el eje Y (no se voltea)
        rb.constraints = RigidbodyConstraints.FreezeRotationX | RigidbodyConstraints.FreezeRotationZ;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.Continuous;
        agarreActual = agarreNormal;

        if (caballitoAlTurbo && GetComponent<CaballitoCombi>() == null)
            gameObject.AddComponent<CaballitoCombi>();

        if (sinFriccion)
        {
            // El agarre lo maneja este script, asi que el suelo no debe frenar ni atorar la combi
            PhysicsMaterial material = new PhysicsMaterial();
            material.name = "CombiSinFriccion";
            material.dynamicFriction = 0f;
            material.staticFriction = 0f;
            material.bounciness = 0f;
            material.frictionCombine = PhysicsMaterialCombine.Minimum;
            material.bounceCombine = PhysicsMaterialCombine.Minimum;
            foreach (Collider c in GetComponentsInChildren<Collider>())
                c.sharedMaterial = material;
        }
    }

    void Start()
    {
        if (!usarArduino) return;
        try
        {
            sp = new SerialPort(puerto, baudios);
            sp.ReadTimeout = 5;
            sp.Open();
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("No se pudo abrir " + puerto + ": " + e.Message);
            sp = null;
        }
    }

    void OnDestroy()
    {
        if (sp != null && sp.IsOpen) sp.Close();
    }

    void LeerArduino()
    {
        if (sp == null || !sp.IsOpen) return;
        try
        {
            int ultimo = -1;
            while (sp.BytesToRead > 0) ultimo = sp.ReadByte();
            if (ultimo >= 0) estadoArduino = ultimo;
        }
        catch (System.Exception) { }
    }

    void Update()
    {
        bool arriba = false, abajo = false, izq = false, der = false;
        bool espacio = false, shift = false;

        Keyboard teclado = Keyboard.current;
        if (teclado != null)
        {
            arriba  = Presionada(teclado.wKey, teclado.upArrowKey);
            abajo   = Presionada(teclado.sKey, teclado.downArrowKey);
            der     = Presionada(teclado.dKey, teclado.rightArrowKey);
            izq     = Presionada(teclado.aKey, teclado.leftArrowKey);
            espacio = teclado.spaceKey.isPressed;
            shift   = Presionada(teclado.leftShiftKey, teclado.rightShiftKey);
        }

        LeerArduino();
        arriba  |= (estadoArduino & 1)  != 0;
        izq     |= (estadoArduino & 2)  != 0;
        abajo   |= (estadoArduino & 4)  != 0;
        der     |= (estadoArduino & 8)  != 0;
        espacio |= (estadoArduino & 16) != 0;
        shift   |= (estadoArduino & 32) != 0;

        avance  = (arriba ? 1f : 0f) - (abajo ? 1f : 0f);
        giro    = (der ? 1f : 0f) - (izq ? 1f : 0f);
        freno   = espacio;
        derrape = shift;
    }

    static bool Presionada(UnityEngine.InputSystem.Controls.KeyControl a,
                           UnityEngine.InputSystem.Controls.KeyControl b)
        => a.isPressed || b.isPressed;

    // Lee un valor de una lista del Inspector sin salirse de sus limites
    static float Valor(float[] lista, int indice, float porDefecto)
    {
        if (lista == null || lista.Length == 0) return porDefecto;
        return lista[Mathf.Clamp(indice, 0, lista.Length - 1)];
    }

    void IniciarTurbo(int nivel)
    {
        nivelTurbo = nivel;
        tiempoTurbo = Valor(duracionTurbo, nivel - 1, 1f);
    }

    void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        Vector3 frente = transform.TransformDirection(ejeFrente.normalized);
        Vector3 lado = Vector3.Cross(Vector3.up, frente);

        // Descomponer la velocidad real (incluye empujes de choques)
        Vector3 v = rb.linearVelocity;
        float vAdelante = Vector3.Dot(v, frente);
        float vLado = Vector3.Dot(v, lado);
        float vNorm = Mathf.Clamp01(Mathf.Abs(vAdelante) / Mathf.Max(0.01f, velocidad));

        // --- Volante virtual: sube y baja poco a poco ---
        float tasaVolante;
        if (Mathf.Approximately(giro, 0f))
            tasaVolante = retornoVolante;
        else if (giroSuave != 0f && Mathf.Sign(giro) != Mathf.Sign(giroSuave))
            tasaVolante = respuestaVolante * 1.5f;   // cambio de lado un poco mas rapido
        else
            tasaVolante = respuestaVolante;
        giroSuave = Mathf.MoveTowards(giroSuave, giro, tasaVolante * dt);

        // --- Derrape y carga del turbo ---
        if (!derrapando)
        {
            if (derrape && vAdelante > velocidadMinimaDerrape && Mathf.Abs(giro) > 0.3f)
            {
                derrapando = true;
                direccionDerrape = Mathf.Sign(giro);
                cargaDerrape = 0f;
                nivelCarga = 0;
            }
        }
        else
        {
            bool soltoBoton = !derrape;
            bool muyLento = vAdelante < velocidadMinimaDerrape * 0.5f;
            if (soltoBoton || muyLento || freno)
            {
                // Al soltar el boton con carga, se dispara el turbo del nivel alcanzado
                if (turboDerrape && soltoBoton && !freno && nivelCarga > 0)
                    IniciarTurbo(nivelCarga);

                derrapando = false;
                cargaDerrape = 0f;
                nivelCarga = 0;
            }
            else
            {
                // Se carga mas rapido si el volante va hacia dentro de la curva
                float haciaDentro = (giroSuave * direccionDerrape + 1f) * 0.5f;
                cargaDerrape += dt * Mathf.Lerp(0.75f, 1.25f, haciaDentro);

                nivelCarga = 0;
                for (int i = 0; i < tiempoCarga.Length; i++)
                    if (cargaDerrape >= tiempoCarga[i]) nivelCarga = i + 1;
            }
        }

        // --- Turbo encendido ---
        bool turboActivo = tiempoTurbo > 0f;
        float velocidadMaxima = turboActivo
            ? velocidad * Valor(multiplicadorTurbo, nivelTurbo - 1, 1.2f)
            : velocidad;

        // --- Acelerar / frenar ---
        float objetivo;
        float tasa;
        if (freno)
        {
            objetivo = 0f;
            tasa = frenoDeMano;
        }
        else if (turboActivo)
        {
            // El turbo empuja aunque no aceleres
            objetivo = velocidadMaxima;
            tasa = aceleracionTurbo;
        }
        else if (avance > 0f)
        {
            objetivo = velocidad;
            if (vAdelante < -0.1f) tasa = frenado;
            else if (vAdelante > velocidad) tasa = caidaTurbo;   // termino el turbo: baja suave
            else tasa = aceleracion * (1f - 0.5f * vNorm);
        }
        else if (avance < 0f)
        {
            objetivo = -velocidadReversa;
            tasa = vAdelante > 0.1f ? frenado : aceleracion * 0.6f;
        }
        else
        {
            // Soltaste el acelerador: rueda y se va deteniendo poco a poco
            objetivo = 0f;
            tasa = desaceleracion + resistencia * Mathf.Abs(vAdelante);
        }
        vAdelante = Mathf.MoveTowards(vAdelante, objetivo, tasa * dt);

        // Tope de velocidad: el del turbo, o el normal sin cortar de golpe el exceso
        float tope = turboActivo ? velocidadMaxima : Mathf.Max(velocidad, vAdelante);

        // --- Agarre lateral (cambia suave entre normal y derrape) ---
        float agarreObjetivo = derrapando ? agarreDerrape : agarreNormal;
        agarreActual = Mathf.MoveTowards(agarreActual, agarreObjetivo, cambioAgarre * dt);

        float vLadoNuevo = vLado * Mathf.Exp(-agarreActual * dt);
        float perdida = Mathf.Abs(vLado) - Mathf.Abs(vLadoNuevo);
        if (vAdelante > 0f) vAdelante += perdida * conservarVelocidad;   // las curvas no te frenan de mas
        vAdelante = Mathf.Clamp(vAdelante, -velocidadReversa, tope);

        Vector3 nuevaVelocidad = frente * vAdelante + lado * vLadoNuevo;
        nuevaVelocidad.y = v.y;   // conserva la gravedad
        rb.linearVelocity = nuevaVelocidad;
        velocidadAdelante = vAdelante;

        // --- Giro proporcional a la velocidad e invertido en reversa ---
        float giroEfectivo = giroSuave;
        if (derrapando)
        {
            // Tipo Mario Kart: el sentido del derrape queda fijo y el volante
            // solo abre o cierra la curva
            float cierre = (giroSuave * direccionDerrape + 1f) * 0.5f;   // 0 = abrir, 1 = cerrar
            giroEfectivo = direccionDerrape * Mathf.Lerp(giroDerrapeAbierto, giroDerrapeCerrado, cierre);
        }

        float factorGiro = Mathf.Clamp(vAdelante / velocidadGiroCompleto, -1f, 1f);
        float gradosPorSegundo = giroEfectivo * velocidadGiro * factorGiro;

        if (girarConVelocidadAngular)
        {
            // Mas suave: la fisica gira la combi, sin "teletransportar" la rotacion
            rb.angularVelocity = new Vector3(0f, gradosPorSegundo * Mathf.Deg2Rad, 0f);
        }
        else
        {
            rb.MoveRotation(Quaternion.Euler(0f, gradosPorSegundo * dt, 0f) * rb.rotation);
            rb.angularVelocity = Vector3.zero;
        }

        // --- Se acaba el tiempo del turbo ---
        if (turboActivo)
        {
            tiempoTurbo -= dt;
            if (tiempoTurbo <= 0f)
            {
                tiempoTurbo = 0f;
                nivelTurbo = 0;
            }
        }
    }
}
