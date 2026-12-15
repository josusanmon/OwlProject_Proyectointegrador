using UnityEngine;

/// <summary>
/// "Caballito" al iniciar el turbo: la parte de enfrente de la combi se levanta un poco
/// y regresa muy rapido, como un caballito de moto.
///
/// Es solo visual: se mueve el modelo, no el collider ni la fisica, asi que no afecta el manejo.
/// CombiController agrega este componente solo; no hace falta ponerlo a mano.
/// </summary>
[RequireComponent(typeof(CombiController))]
public class CaballitoCombi : MonoBehaviour
{
    [Tooltip("Grados que se levanta el frente en el turbo nivel 1, 2 y 3")]
    public float[] gradosPorNivel = { 6f, 9f, 13f };
    [Tooltip("Rigidez del resorte: mas alto = sube y baja mas rapido")]
    public float rigidez = 150f;
    [Tooltip("Amortiguacion: mas alto = menos rebote")]
    public float amortiguacion = 14f;
    [Tooltip("Metros que sube todo el modelo por cada grado de inclinacion (da mas golpe visual)")]
    public float elevacionPorGrado = 0.03f;

    CombiController combi;
    Transform pivote;
    Vector3 ejeInclinacion;
    Vector3 posicionPivote;
    float escalaY = 1f;
    float angulo;
    float velocidadAngular;
    float factorImpulso = 0.033f;
    int nivelPrevio;

    void Awake()
    {
        combi = GetComponent<CombiController>();

        // Todos los renderers del modelo (sin incluir particulas ni estelas)
        var modelos = new System.Collections.Generic.List<Renderer>();
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            if (r is MeshRenderer || r is SkinnedMeshRenderer) modelos.Add(r);

        if (modelos.Count == 0)
        {
            enabled = false;
            return;
        }

        // Caja que cubre el modelo, en coordenadas locales de la combi
        Bounds caja = new Bounds();
        bool primero = true;
        foreach (Renderer r in modelos)
        {
            Bounds b = r.bounds;
            for (int i = 0; i < 8; i++)
            {
                Vector3 esquina = b.center + Vector3.Scale(b.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                Vector3 local = transform.InverseTransformPoint(esquina);
                if (primero) { caja = new Bounds(local, Vector3.zero); primero = false; }
                else caja.Encapsulate(local);
            }
        }

        Vector3 frente = combi.ejeFrente.normalized;
        Vector3 absFrente = new Vector3(Mathf.Abs(frente.x), Mathf.Abs(frente.y), Mathf.Abs(frente.z));
        float medioLargo = Vector3.Dot(caja.extents, absFrente);

        // El frente sube girando alrededor de las llantas traseras
        ejeInclinacion = Vector3.Cross(frente, Vector3.up).normalized;
        Vector3 posPivote = caja.center - frente * medioLargo * 0.6f;
        posPivote.y = caja.min.y;

        pivote = new GameObject("PivoteVisual").transform;
        pivote.SetParent(transform, false);
        pivote.localPosition = posPivote;
        posicionPivote = posPivote;
        escalaY = Mathf.Max(0.0001f, Mathf.Abs(transform.lossyScale.y));
        pivote.localRotation = Quaternion.identity;

        foreach (Renderer r in modelos)
        {
            if (r.transform == transform)
            {
                // El modelo esta en el mismo objeto que la fisica: se hace una copia visual hija
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;

                GameObject copia = new GameObject("Modelo Visual");
                copia.layer = gameObject.layer;
                copia.transform.SetParent(transform, false);
                copia.transform.SetParent(pivote, true);
                copia.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                MeshRenderer nuevo = copia.AddComponent<MeshRenderer>();
                nuevo.sharedMaterials = r.sharedMaterials;
                nuevo.shadowCastingMode = r.shadowCastingMode;
                nuevo.receiveShadows = r.receiveShadows;
                r.enabled = false;
            }
            else
            {
                r.transform.SetParent(pivote, true);
            }
        }

        // Cuanto vale el empuje inicial para que el frente suba justo los grados pedidos
        float k = Mathf.Max(1f, rigidez);
        float w0 = Mathf.Sqrt(k);
        float z = Mathf.Clamp(amortiguacion / (2f * w0), 0.1f, 0.95f);
        float wd = w0 * Mathf.Sqrt(1f - z * z);
        float tPico = Mathf.Atan2(wd, z * w0) / wd;
        factorImpulso = Mathf.Exp(-z * w0 * tPico) * Mathf.Sin(wd * tPico) / wd;
    }

    static float Valor(float[] lista, int indice)
    {
        if (lista == null || lista.Length == 0) return 0f;
        return lista[Mathf.Clamp(indice, 0, lista.Length - 1)];
    }

    void Update()
    {
        if (pivote == null) return;

        int nivel = combi.NivelTurboActivo;
        if (nivel > 0 && nivelPrevio == 0)
        {
            // Empujon al empezar el turbo
            float grados = Valor(gradosPorNivel, nivel - 1);
            velocidadAngular += grados / Mathf.Max(0.001f, factorImpulso);
        }
        nivelPrevio = nivel;

        // Resorte con amortiguacion: sube rapido y regresa
        float dt = Mathf.Min(Time.deltaTime, 0.033f);
        float aceleracion = -rigidez * angulo - amortiguacion * velocidadAngular;
        velocidadAngular += aceleracion * dt;
        angulo += velocidadAngular * dt;

        pivote.localRotation = Quaternion.AngleAxis(angulo, ejeInclinacion);
        pivote.localPosition = posicionPivote + Vector3.up * (Mathf.Max(0f, angulo) * elevacionPorGrado / escalaY);
    }
}
