using UnityEngine;

/// <summary>
/// Camara en tercera persona que sigue a la combi.
///
///  - El campo de vision (FOV) se abre con la velocidad: da sensacion de rapidez.
///  - Si un edificio/poste queda entre la combi y la camara, la camara se acerca
///    en lugar de atravesarlo (SphereCast).
///  - Turbo de derrape: al empezar el turbo la camara da un acercamiento rapido
///    (mas fuerte mientras mas alto el nivel) y despues tiembla mientras dura el turbo.
/// </summary>
[RequireComponent(typeof(Camera))]
public class CamaraSigueCombi : MonoBehaviour
{
    [Header("Objetivo")]
    public Transform objetivo;                       // arrastra aqui Combi1

    [Header("Posicion de la camara (relativa a la combi)")]
    // X = lados, Y = altura, Z = adelante/atras.
    // Si el frente de la combi es +Z, atras es -Z.
    // Si el frente es +X, usa (-10, 4, 0).
    public Vector3 desplazamiento = new Vector3(0f, 4f, -10f);

    [Header("Ajustes")]
    public float alturaDeMira = 1.5f;                // punto de la combi al que mira
    public float suavizado = 5f;                     // mas alto = camara mas pegada

    [Header("Campo de vision dinamico")]
    public float fovParado = 60f;
    public float fovVelocidadMaxima = 72f;
    [Tooltip("Apertura extra del campo de vision mientras el turbo esta encendido")]
    public float fovExtraTurbo = 10f;

    [Header("Suavidad del giro")]
    [Tooltip("Segundos que tarda la camara en alinearse con la combi. Mas alto = giro de camara mas suave")]
    public float suavizadoGiro = 0.12f;

    [Header("Turbo: acercamiento al empezar")]
    [Tooltip("Cuanto se acerca la camara (fraccion de la distancia) en el turbo nivel 1, 2 y 3")]
    public float[] acercamiento = { 0.08f, 0.14f, 0.26f };
    [Tooltip("Segundos que tarda la camara en regresar a su lugar")]
    public float duracionAcercamiento = 0.5f;

    [Header("Turbo: temblor mientras dura")]
    [Tooltip("Metros que tiembla la camara en el nivel 1, 2 y 3")]
    public float[] temblorPosicion = { 0.03f, 0.08f, 0.16f };
    [Tooltip("Grados que tiembla la camara en el nivel 1, 2 y 3")]
    public float[] temblorRotacion = { 0.15f, 0.4f, 0.8f };
    [Tooltip("Que tan rapido vibra")]
    public float frecuenciaTemblor = 22f;

    [Header("Evitar atravesar paredes")]
    public bool evitarObstaculos = true;
    public float radioColision = 0.4f;
    public LayerMask capasObstaculo = ~0;

    Camera cam;
    CombiController combi;
    float anguloCamara;
    float velocidadAngulo;
    bool anguloIniciado;

    // Posicion y rotacion "limpias" (sin temblor), para que el temblor no se acumule
    Vector3 posicionBase;
    Quaternion rotacionBase;
    bool baseIniciada;

    int nivelTurboPrevio;
    float tiempoAcercamiento = -1f;
    float fuerzaAcercamiento;
    float temblorIntensidad;
    int nivelTemblor = 1;

    void Awake()
    {
        cam = GetComponent<Camera>();
        if (objetivo != null) combi = objetivo.GetComponentInParent<CombiController>();
    }

    static float Valor(float[] lista, int indice)
    {
        if (lista == null || lista.Length == 0) return 0f;
        return lista[Mathf.Clamp(indice, 0, lista.Length - 1)];
    }

    void LateUpdate()
    {
        if (objetivo == null) return;
        float dt = Time.deltaTime;

        if (!baseIniciada)
        {
            posicionBase = transform.position;
            rotacionBase = transform.rotation;
            baseIniciada = true;
        }

        // --- Turbo: detectar cuando empieza ---
        int nivelTurbo = combi != null ? combi.NivelTurboActivo : 0;
        if (nivelTurbo > 0 && nivelTurboPrevio == 0)
        {
            tiempoAcercamiento = 0f;
            fuerzaAcercamiento = Valor(acercamiento, nivelTurbo - 1);
        }
        if (nivelTurbo > 0) nivelTemblor = nivelTurbo;
        nivelTurboPrevio = nivelTurbo;

        // Acercamiento: baja rapido y regresa suave
        float acerca = 0f;
        if (tiempoAcercamiento >= 0f && duracionAcercamiento > 0f)
        {
            tiempoAcercamiento += dt;
            float u = Mathf.Clamp01(tiempoAcercamiento / duracionAcercamiento);
            acerca = fuerzaAcercamiento * (1f - Mathf.SmoothStep(0f, 1f, u));
            if (u >= 1f) tiempoAcercamiento = -1f;
        }

        // Solo se usa el giro en Y de la combi, para que la camara no se incline
        float anguloObjetivo = objetivo.eulerAngles.y;
        if (!anguloIniciado)
        {
            anguloCamara = anguloObjetivo;
            anguloIniciado = true;
        }
        anguloCamara = Mathf.SmoothDampAngle(anguloCamara, anguloObjetivo, ref velocidadAngulo, suavizadoGiro);
        Quaternion giro = Quaternion.Euler(0f, anguloCamara, 0f);
        Vector3 puntoMira = objetivo.position + Vector3.up * alturaDeMira;
        Vector3 posicionDeseada = objetivo.position + giro * (desplazamiento * (1f - acerca));

        if (evitarObstaculos)
            posicionDeseada = AjustarPorObstaculos(puntoMira, posicionDeseada);

        // Durante el acercamiento la camara reacciona mas rapido para que se note el golpe
        float t = 1f - Mathf.Exp(-(suavizado + acerca * 40f) * dt);
        posicionBase = Vector3.Lerp(posicionBase, posicionDeseada, t);

        Quaternion rotacionDeseada = Quaternion.LookRotation(puntoMira - posicionBase);
        rotacionBase = Quaternion.Slerp(rotacionBase, rotacionDeseada, t);

        // --- Temblor: sube rapido al empezar el turbo y se apaga suave al terminar ---
        temblorIntensidad = Mathf.MoveTowards(temblorIntensidad, nivelTurbo > 0 ? 1f : 0f,
                                              (nivelTurbo > 0 ? 8f : 4f) * dt);
        Vector3 desplazamientoTemblor = Vector3.zero;
        Quaternion giroTemblor = Quaternion.identity;
        if (temblorIntensidad > 0.001f)
        {
            float amplitudPos = Valor(temblorPosicion, nivelTemblor - 1) * temblorIntensidad;
            float amplitudRot = Valor(temblorRotacion, nivelTemblor - 1) * temblorIntensidad;
            float tt = Time.time * frecuenciaTemblor;
            float rx = (Mathf.PerlinNoise(tt, 0.0f) - 0.5f) * 2f;
            float ry = (Mathf.PerlinNoise(0.0f, tt + 17.3f) - 0.5f) * 2f;
            float rz = (Mathf.PerlinNoise(tt + 31.7f, tt) - 0.5f) * 2f;
            desplazamientoTemblor = (rotacionBase * Vector3.right * rx + rotacionBase * Vector3.up * ry) * amplitudPos;
            giroTemblor = Quaternion.Euler(ry * amplitudRot, rx * amplitudRot, rz * amplitudRot * 1.5f);
        }

        transform.SetPositionAndRotation(posicionBase + desplazamientoTemblor, rotacionBase * giroTemblor);

        if (combi != null)
        {
            float fov = Mathf.Lerp(fovParado, fovVelocidadMaxima, combi.VelocidadNormalizada);
            if (combi.TurboActivo) fov += fovExtraTurbo;
            cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, fov, 1f - Mathf.Exp(-suavizado * dt));
        }
    }

    Vector3 AjustarPorObstaculos(Vector3 desde, Vector3 hasta)
    {
        Vector3 dir = hasta - desde;
        float distancia = dir.magnitude;
        if (distancia < 0.01f) return hasta;
        dir /= distancia;

        RaycastHit[] golpes = Physics.SphereCastAll(desde, radioColision, dir, distancia,
                                                    capasObstaculo, QueryTriggerInteraction.Ignore);
        float masCercano = distancia;
        foreach (RaycastHit g in golpes)
        {
            // Ignorar los colliders de la propia combi
            if (g.transform.IsChildOf(objetivo.root)) continue;
            if (g.distance > 0f && g.distance < masCercano) masCercano = g.distance;
        }
        return desde + dir * masCercano;
    }
}
