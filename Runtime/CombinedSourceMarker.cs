using System.Collections.Generic;
using UnityEngine;

namespace Gazelle221B.MeshCellCombiner
{
    [AddComponentMenu("")]
    [DisallowMultipleComponent]
    public sealed class CombinedSourceMarker : MonoBehaviour
    {
        [SerializeField, HideInInspector] List<MeshRenderer> m_Renderers = new List<MeshRenderer>();
        // Store identifiers for renderers in other scenes because Unity cannot serialize cross-scene references.
        [SerializeField, HideInInspector] List<string> m_ExternalRendererIds = new List<string>();

        public IReadOnlyList<MeshRenderer> Renderers => m_Renderers;
        public IReadOnlyList<string> ExternalRendererIds => m_ExternalRendererIds;

        public void SetSources(IEnumerable<MeshRenderer> renderers, IEnumerable<string> externalRendererIds)
        {
            m_Renderers = new List<MeshRenderer>(renderers);
            m_ExternalRendererIds = new List<string>(externalRendererIds);
        }
    }
}
