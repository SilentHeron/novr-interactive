using UnityEngine;

namespace NOVR.VrUi.SpecialBehavior;

// Own a separate multiplier so native color/alpha animation keeps working.
// Attach only to instruments, compass and generated pitch ladder: never to
// a whole HUD canvas containing target, flight-path or missile-warning markers.
[DefaultExecutionOrder(90)]
internal sealed class InstrumentBrightness : MonoBehaviour
{
    private HudCanvasGroupLease? _group;
    internal static void Add(Transform target)
    {
        if (!target.TryGetComponent<InstrumentBrightness>(out _))
            target.gameObject.AddComponent<InstrumentBrightness>();
    }
    private void Awake()
    {
        _group = new HudCanvasGroupLease(gameObject);
    }
    private void LateUpdate()
    {
        _group?.Apply(ModConfiguration.Instance.InstrumentBrightness.Value);
    }
    private void OnDisable()
    {
        _group?.Restore();
    }
    private void OnDestroy()
    {
        _group?.Release();
    }
}
