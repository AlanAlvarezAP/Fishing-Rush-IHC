using TMPro;
using UnityEngine;

/// <summary>
/// Copia en cada frame el texto de otro TMP (la "fuente") a este. Lo usa el HUD de la tablet del
/// conductor (Canvas_Boat): el tiempo y el puntaje los siguen calculando FishingTimerHUD y
/// FishingCounterManager en el HUD del pescador (que en la tablet esta oculto, pero se sigue actualizando),
/// y aqui solo se muestran. Lo crea la herramienta Fishing Rush > Crear HUD del conductor.
/// </summary>
[RequireComponent(typeof(TMP_Text))]
public class EspejoTextoHUD : MonoBehaviour
{
    [Tooltip("Texto original del HUD del pescador (TimerText, CountText...)")]
    public TMP_Text fuente;

    private TMP_Text destino;

    private void Awake()
    {
        destino = GetComponent<TMP_Text>();
    }

    private void OnEnable()
    {
        Copiar();
    }

    private void LateUpdate()
    {
        Copiar();
    }

    private void Copiar()
    {
        if (fuente == null || destino == null) return;
        string texto = fuente.text;
        if (destino.text != texto) destino.text = texto;
    }
}
