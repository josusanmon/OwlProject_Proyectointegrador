using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Efectos visuales de la combi, creados por codigo al iniciar:
///  - Faros delanteros (luces Spot). Tecla L para encender/apagar.
///  - Luces de freno: el material "Luz_Trasera" brilla mas al frenar.
///  - Humo del escape, mas denso al acelerar.
///  - Humo de llantas al usar el freno de mano con velocidad.
///  - Reflejos dinamicos: un Reflection Probe en tiempo real que sigue a la
///    combi, para que la pintura y los vidrios reflejen la calle y el cielo.
///
/// Se agrega solo a la combi (la que tiene CombiController). Para cambiar
/// valores en el editor, agreguen el componente a mano y ya no se creara otro.
/// </summary>
[RequireComponent(typeof(CombiController))]
public class EfectosCombi : MonoBehaviour
{
    [Header("Faros")]
    public bool farosEncendidos = true;
    public Color colorFaros = new Color(1f, 0.93f, 0.8f);
    public float intensidadFaros = 6f;
    public float alcanceFaros = 45f;

    [Header("Luces de freno")]
    public string materialLuzTrasera = "Luz_Trasera";
    public Color colorFreno = new Color(1f, 0.06f, 0.03f);
    public float brilloNormal = 1.2f;
    public float brilloFrenando = 8f;

    [Header("Humo")]
    public bool humoEscape = true;
    public bool humoLlantas = true;

    [Header("Chispas del derrape (cargan el turbo)")]
    public bool chispasDerrape = true;
    public Color colorChispaInicial = new Color(1f, 0.85f, 0.45f);   // derrape sin carga
    public Color colorNivel1 = new Color(0.25f, 0.6f, 1f);           // azul
    public Color colorNivel2 = new Color(1f, 0.55f, 0.1f);           // naranja
    public Color colorNivel3 = new Color(1f, 0.12f, 0.08f);          // rojo
    [Tooltip("Brillo de chispas, llamas y lineas (con Bloom se ven mas luminosas)")]
    public float brillo = 2.5f;

    [Header("Turbo: llamas y lineas de velocidad")]
    public bool llamasTurbo = true;
    [Tooltip("Lineas luminosas que siguen a la combi (solo en el turbo nivel 3)")]
    public bool lineasVelocidad = true;

    [Header("Reflejos dinamicos")]
    public bool reflejosDinamicos = true;
    [Tooltip("Segundos entre actualizaciones del Reflection Probe")]
    public float intervaloReflejos = 0.2f;

    CombiController combi;
    readonly List<Light> faros = new List<Light>();
    readonly List<Renderer> lucesTraseras = new List<Renderer>();
    MaterialPropertyBlock bloque;
    ParticleSystem escape;
    readonly List<ParticleSystem> humoRuedas = new List<ParticleSystem>();
    readonly List<ParticleSystem> chispasRuedas = new List<ParticleSystem>();
    readonly List<ParticleSystem> brillosRuedas = new List<ParticleSystem>();
    readonly List<ParticleSystem> llamas = new List<ParticleSystem>();
    readonly List<TrailRenderer> lineas = new List<TrailRenderer>();
    Material materialBrillo;
    int nivelCargaPrevio;
    int nivelTurboPrevio;
    int nivelLlamaAplicado = -1;
    ReflectionProbe sonda;
    float siguienteReflejo;
    bool estabaFrenando;

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void CrearAutomaticamente()
    {
        foreach (var c in FindObjectsByType<CombiController>(FindObjectsSortMode.None))
            if (c.GetComponent<EfectosCombi>() == null)
                c.gameObject.AddComponent<EfectosCombi>();
    }

    void Start()
    {
        combi = GetComponent<CombiController>();
        bloque = new MaterialPropertyBlock();

        // Caja que envuelve a la combi, en coordenadas locales
        Bounds caja = CajaLocal();
        Vector3 frente = combi.ejeFrente.normalized;
        Vector3 arriba = Vector3.up;
        Vector3 lado = Vector3.Cross(arriba, frente);
        float largo = Mathf.Abs(Vector3.Dot(caja.extents, Abs(frente)));
        float ancho = Mathf.Abs(Vector3.Dot(caja.extents, Abs(lado)));
        float alto = caja.extents.y;
        Vector3 centro = caja.center;

        CrearFaros(centro, frente, lado, largo, ancho, alto);
        BuscarLucesTraseras();

        Material humo = Resources.Load<Material>("Efectos/Humo");
        if (humo != null)
        {
            if (humoEscape)
            {
                Vector3 posEscape = centro - frente * (largo * 0.98f) + lado * (ancho * 0.55f) - arriba * (alto * 0.75f);
                escape = CrearHumo("Humo Escape", posEscape, -frente, humo, 0.25f, 0.9f, new Color(0.55f, 0.55f, 0.55f, 0.35f));
            }
            if (humoLlantas)
            {
                foreach (float s in new[] { -1f, 1f })
                {
                    Vector3 pos = centro - frente * (largo * 0.6f) + lado * (ancho * 0.8f * s) - arriba * (alto * 0.95f);
                    var ps = CrearHumo("Humo Llanta", pos, arriba, humo, 0.8f, 2.6f, new Color(0.85f, 0.85f, 0.85f, 0.45f));
                    var em = ps.emission; em.rateOverTime = 0f;
                    humoRuedas.Add(ps);
                }
            }
            materialBrillo = CrearMaterialBrillo(humo, brillo);

            if (chispasDerrape)
            {
                foreach (float lado2 in new[] { -1f, 1f })
                {
                    Vector3 posRueda = centro - frente * (largo * 0.6f) + lado * (ancho * 0.8f * lado2) - arriba * (alto * 0.95f);
                    Vector3 dirChispas = (-frente * 0.6f + lado * lado2 * 0.5f + arriba * 0.7f).normalized;
                    chispasRuedas.Add(CrearChispas("Chispas Llanta", posRueda, dirChispas, materialBrillo));
                    brillosRuedas.Add(CrearBrillo("Brillo Llanta", posRueda + arriba * (alto * 0.15f), materialBrillo));
                }
            }

            if (llamasTurbo)
            {
                // La combi no tiene escapes: se simulan dos, en las esquinas traseras de abajo
                foreach (float lado3 in new[] { -1f, 1f })
                {
                    Vector3 posLlama = centro - frente * (largo * 1.0f) + lado * (ancho * 0.75f * lado3) - arriba * (alto * 0.7f);
                    llamas.Add(CrearLlama("Llama Turbo", posLlama, -frente, materialBrillo));
                }
            }

            if (lineasVelocidad)
            {
                Vector3[] puntosLineas =
                {
                    lado * (ancho * 1.02f) + arriba * (alto * 0.5f) + frente * (largo * 0.2f),
                    lado * (-ancho * 1.02f) + arriba * (alto * 0.5f) + frente * (largo * 0.2f),
                    lado * (ancho * 1.02f) - arriba * (alto * 0.4f) - frente * (largo * 0.5f),
                    lado * (-ancho * 1.02f) - arriba * (alto * 0.4f) - frente * (largo * 0.5f),
                    lado * (ancho * 0.7f) + arriba * (alto * 1.05f) - frente * (largo * 0.7f),
                    lado * (-ancho * 0.7f) + arriba * (alto * 1.05f) - frente * (largo * 0.7f)
                };
                foreach (Vector3 punto in puntosLineas)
                    lineas.Add(CrearLinea(centro + punto, materialBrillo));
            }
        }
        else
        {
            Debug.LogWarning("EfectosCombi: no se encontro Resources/Efectos/Humo.mat, no habra humo.");
        }

        if (reflejosDinamicos) CrearSondaReflejos(caja);
    }

    void Update()
    {
        Keyboard teclado = Keyboard.current;
        if (teclado != null && teclado.lKey.wasPressedThisFrame)
            farosEncendidos = !farosEncendidos;
        foreach (var f in faros) f.enabled = farosEncendidos;

        // Luces de freno
        bool frenando = combi.Frenando;
        if (frenando != estabaFrenando || Time.frameCount < 3)
        {
            Color c = colorFreno * (frenando ? brilloFrenando : brilloNormal);
            foreach (var r in lucesTraseras)
            {
                r.GetPropertyBlock(bloque);
                bloque.SetColor(EmissionColorId, c);
                r.SetPropertyBlock(bloque);
            }
            estabaFrenando = frenando;
        }

        // Humo del escape: mas denso al acelerar
        if (escape != null)
        {
            var em = escape.emission;
            em.rateOverTime = 6f + 40f * Mathf.Max(0f, Mathf.Abs(combi.Avance)) * (1f - combi.VelocidadNormalizada * 0.7f);
        }

        // Humo de llantas con freno de mano o derrape, segun la velocidad
        float derrape = (combi.FrenoDeMano || combi.Derrapando) ? Mathf.InverseLerp(3f, 12f, Mathf.Abs(combi.VelocidadAdelante)) : 0f;
        foreach (var ps in humoRuedas)
        {
            var em = ps.emission;
            em.rateOverTime = 60f * derrape;
        }

        // --- Chispas del derrape: el color y la fuerza indican el nivel del turbo ---
        int nivelCarga = combi.NivelCargaDerrape;
        if (chispasDerrape)
        {
            bool chispeando = combi.Derrapando;
            Color colorNivelActual = ColorNivel(nivelCarga);
            float fuerza = 1f + nivelCarga * 0.5f;   // mas grandes e intensas con cada nivel
            bool subioNivel = chispeando && nivelCarga > nivelCargaPrevio;

            for (int idx = 0; idx < chispasRuedas.Count; idx++)
            {
                ParticleSystem chispa = chispasRuedas[idx];
                var principal = chispa.main;
                principal.startColor = colorNivelActual;
                principal.startSize = new ParticleSystem.MinMaxCurve(0.1f * fuerza, 0.18f * fuerza);
                var emision = chispa.emission;
                emision.rateOverTime = chispeando ? 50f + 60f * nivelCarga : 0f;
                if (subioNivel) chispa.Emit(30);

                ParticleSystem resplandor = brillosRuedas[idx];
                var principalBrillo = resplandor.main;
                principalBrillo.startColor = colorNivelActual;
                principalBrillo.startSize = 0.6f + 0.35f * nivelCarga;
                var emisionBrillo = resplandor.emission;
                emisionBrillo.rateOverTime = chispeando ? 30f : 0f;
                if (subioNivel) resplandor.Emit(3);
            }
        }
        nivelCargaPrevio = nivelCarga;

        // --- Turbo: llamas en las esquinas traseras y lineas luminosas (solo nivel 3) ---
        int nivelTurbo = combi.NivelTurboActivo;
        if (llamasTurbo)
        {
            if (nivelTurbo > 0 && nivelTurbo != nivelLlamaAplicado)
            {
                foreach (ParticleSystem llamaEstilo in llamas) AplicarEstiloLlama(llamaEstilo, nivelTurbo);
                nivelLlamaAplicado = nivelTurbo;
            }
            bool arranco = nivelTurbo > 0 && nivelTurboPrevio == 0;
            foreach (ParticleSystem llamaEmisor in llamas)
            {
                var emisionLlama = llamaEmisor.emission;
                emisionLlama.rateOverTime = nivelTurbo > 0 ? 120f + 70f * nivelTurbo : 0f;
                if (arranco) llamaEmisor.Emit(30 + 15 * nivelTurbo);   // estallido al arrancar
            }
        }
        if (lineasVelocidad)
        {
            bool lineasActivas = nivelTurbo == 3;
            foreach (TrailRenderer linea in lineas) linea.emitting = lineasActivas;
        }
        nivelTurboPrevio = nivelTurbo;

        // Reflejos: la sonda sigue a la combi sin girar y se actualiza cada cierto tiempo
        if (sonda != null)
        {
            sonda.transform.SetPositionAndRotation(transform.position + Vector3.up * 1.5f, Quaternion.identity);
            if (Time.time >= siguienteReflejo)
            {
                sonda.RenderProbe();
                siguienteReflejo = Time.time + intervaloReflejos;
            }
        }
    }

    void CrearFaros(Vector3 centro, Vector3 frente, Vector3 lado, float largo, float ancho, float alto)
    {
        foreach (float s in new[] { -1f, 1f })
        {
            var go = new GameObject(s < 0 ? "Faro Izquierdo" : "Faro Derecho");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = centro + frente * (largo * 1.01f) + lado * (ancho * 0.6f * s) - Vector3.up * (alto * 0.25f);
            go.transform.localRotation = Quaternion.LookRotation(frente - Vector3.up * 0.12f, Vector3.up);

            var luz = go.AddComponent<Light>();
            luz.type = LightType.Spot;
            luz.color = colorFaros;
            luz.intensity = intensidadFaros;
            luz.range = alcanceFaros;
            luz.spotAngle = 70f;
            luz.innerSpotAngle = 35f;
            luz.shadows = LightShadows.None;
            luz.renderMode = LightRenderMode.ForcePixel;
            faros.Add(luz);
        }
    }

    void BuscarLucesTraseras()
    {
        foreach (var r in GetComponentsInChildren<Renderer>())
            foreach (var m in r.sharedMaterials)
                if (m != null && m.name.StartsWith(materialLuzTrasera))
                {
                    lucesTraseras.Add(r);
                    break;
                }
    }

    ParticleSystem CrearHumo(string nombre, Vector3 posLocal, Vector3 direccionLocal, Material material,
                             float tamano, float vida, Color color)
    {
        var go = new GameObject(nombre);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = posLocal;
        go.transform.localRotation = Quaternion.LookRotation(direccionLocal, Vector3.up);

        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(vida * 0.7f, vida * 1.3f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(tamano * 0.7f, tamano * 1.3f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = color;
        main.gravityModifier = -0.05f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape; // el tamano no depende de la escala de la combi
        main.maxParticles = 300;

        var em = ps.emission;
        em.rateOverTime = 10f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 12f;
        shape.radius = 0.05f;

        var tam = ps.sizeOverLifetime;
        tam.enabled = true;
        tam.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.6f, 1f, 3f));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.5f, 0.5f);

        var ruido = ps.noise;
        ruido.enabled = true;
        ruido.strength = 0.4f;
        ruido.frequency = 0.6f;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.sortMode = ParticleSystemSortMode.Distance;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        ps.Play();
        return ps;
    }

    Color ColorNivel(int nivel)
    {
        switch (nivel)
        {
            case 1: return colorNivel1;
            case 2: return colorNivel2;
            case 3: return colorNivel3;
            default: return colorChispaInicial;
        }
    }

    // Material brillante (aditivo) basado en el material del humo
    Material CrearMaterialBrillo(Material baseMat, float intensidad)
    {
        var m = new Material(baseMat);
        m.name = "Brillo (se crea al jugar)";
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
        Color tinte = new Color(intensidad, intensidad, intensidad, 1f);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", tinte);
        else if (m.HasProperty("_Color")) m.SetColor("_Color", tinte);
        return m;
    }

    GameObject NuevoEmisor(string nombre, Vector3 posLocal, Vector3 direccionLocal)
    {
        var go = new GameObject(nombre);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = posLocal;
        go.transform.localRotation = Quaternion.LookRotation(direccionLocal, Vector3.up);
        return go;
    }

    // Se desvanece de blanco opaco a transparente
    Gradient GradienteDesvanece(float alphaInicial)
    {
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(alphaInicial, 0f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    // Chispas largas y brillantes que salen de las llantas al derrapar
    ParticleSystem CrearChispas(string nombre, Vector3 posLocal, Vector3 direccionLocal, Material material)
    {
        var go = NuevoEmisor(nombre, posLocal, direccionLocal);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 9f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.18f);
        main.startColor = Color.white;
        main.gravityModifier = 1.4f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;   // el tamano no depende de la escala de la combi
        main.maxParticles = 400;

        var em = ps.emission;
        em.rateOverTime = 0f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 32f;
        shape.radius = 0.05f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = GradienteDesvanece(1f);

        var tam = ps.sizeOverLifetime;
        tam.enabled = true;
        tam.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.25f));

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = ParticleSystemRenderMode.Stretch;   // chispas alargadas
        r.lengthScale = 3.5f;
        r.velocityScale = 0.1f;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        ps.Play();
        return ps;
    }

    // Resplandor de color en la llanta: es el que dice en que nivel va el turbo
    ParticleSystem CrearBrillo(string nombre, Vector3 posLocal, Material material)
    {
        var go = NuevoEmisor(nombre, posLocal, Vector3.forward);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.12f, 0.2f);
        main.startSpeed = 0f;
        main.startSize = 0.8f;
        main.startColor = Color.white;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.maxParticles = 60;

        var em = ps.emission;
        em.rateOverTime = 0f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Sphere;
        shape.radius = 0.02f;

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = GradienteDesvanece(0.9f);

        var tam = ps.sizeOverLifetime;
        tam.enabled = true;
        tam.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.8f, 1f, 1.3f));

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        ps.Play();
        return ps;
    }

    // Llama del turbo, sale hacia atras desde una esquina de la combi
    ParticleSystem CrearLlama(string nombre, Vector3 posLocal, Vector3 direccionLocal, Material material)
    {
        var go = NuevoEmisor(nombre, posLocal, direccionLocal);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 1f;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.32f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(7f, 11f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 0.8f);
        main.startColor = Color.white;
        main.gravityModifier = 0f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Shape;
        main.maxParticles = 300;

        var em = ps.emission;
        em.rateOverTime = 0f;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 6f;
        shape.radius = 0.08f;

        var tam = ps.sizeOverLifetime;
        tam.enabled = true;
        tam.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.2f));

        var col = ps.colorOverLifetime;
        col.enabled = true;
        col.color = GradienteDesvanece(1f);   // se reemplaza segun el nivel (AplicarEstiloLlama)

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = material;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        ps.Play();
        return ps;
    }

    // Color, tamano y fuerza de la llama segun el nivel del turbo
    void AplicarEstiloLlama(ParticleSystem ps, int nivel)
    {
        Color c = ColorNivel(nivel);
        Color nucleo = Color.Lerp(Color.white, c, 0.25f);   // centro caliente, casi blanco

        var col = ps.colorOverLifetime;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(nucleo, 0f), new GradientColorKey(c, 0.45f), new GradientColorKey(c, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = grad;

        var main = ps.main;
        float tam = 0.45f + 0.2f * nivel;
        main.startSize = new ParticleSystem.MinMaxCurve(tam * 0.8f, tam * 1.2f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(6f + 2f * nivel, 10f + 3f * nivel);
    }

    // Linea luminosa que deja una estela detras de la combi (rojo, naranja y amarillo)
    TrailRenderer CrearLinea(Vector3 posLocal, Material material)
    {
        var go = new GameObject("Linea de Velocidad");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = posLocal;

        var tr = go.AddComponent<TrailRenderer>();
        tr.sharedMaterial = material;
        tr.time = 0.45f;
        tr.minVertexDistance = 0.15f;
        tr.alignment = LineAlignment.View;
        tr.textureMode = LineTextureMode.Stretch;
        tr.numCapVertices = 3;
        tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        tr.receiveShadows = false;
        tr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
        tr.widthMultiplier = 0.28f;

        var g = new Gradient();
        g.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(1f, 0.92f, 0.35f), 0f),    // amarillo
                new GradientColorKey(new Color(1f, 0.5f, 0.1f), 0.45f),   // naranja
                new GradientColorKey(new Color(0.95f, 0.12f, 0.05f), 1f)  // rojo
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.7f, 0.5f), new GradientAlphaKey(0f, 1f) });
        tr.colorGradient = g;
        tr.emitting = false;
        return tr;
    }

    void CrearSondaReflejos(Bounds caja)
    {
        var go = new GameObject("Reflejos Dinamicos");
        go.transform.position = transform.position + Vector3.up * 1.5f;
        sonda = go.AddComponent<ReflectionProbe>();
        sonda.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
        sonda.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
        sonda.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
        sonda.resolution = 128;
        sonda.size = new Vector3(120f, 60f, 120f);
        sonda.boxProjection = false;
        sonda.importance = 10;
        sonda.hdr = true;
        sonda.farClipPlane = 300f;

        // La sonda esta dentro de la combi: hay que excluirla para no reflejar su interior.
        // Si existe la capa "Jugador", se usa; si no, se recorta con el plano cercano.
        int capa = LayerMask.NameToLayer("Jugador");
        if (capa >= 0)
        {
            foreach (var t in GetComponentsInChildren<Transform>(true)) t.gameObject.layer = capa;
            sonda.cullingMask = ~(1 << capa);
            sonda.nearClipPlane = 0.3f;
        }
        else
        {
            sonda.nearClipPlane = Mathf.Max(0.3f, caja.extents.magnitude * transform.lossyScale.x * 0.9f);
        }
        sonda.RenderProbe();
    }

    Bounds CajaLocal()
    {
        var renderers = GetComponentsInChildren<Renderer>();
        var b = new Bounds(Vector3.zero, Vector3.zero);
        bool primero = true;
        foreach (var r in renderers)
        {
            if (r is ParticleSystemRenderer) continue;
            var wb = r.bounds;
            // Las 8 esquinas de cada caja, pasadas a espacio local
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = wb.center + Vector3.Scale(wb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 l = transform.InverseTransformPoint(p);
                if (primero) { b = new Bounds(l, Vector3.zero); primero = false; }
                else b.Encapsulate(l);
            }
        }
        return b;
    }

    static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
}
