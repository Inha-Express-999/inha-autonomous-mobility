using UnityEngine;
using UnityEngine.UI;

namespace InhaExpress.Client.Presentation
{
    /// <summary>Map view mode glyph: one square (기본, single view) or a 2×2 grid (전체, one view per vehicle).</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class ViewModeIcon : MaskableGraphic
    {
        private bool fleet;

        public bool Fleet
        {
            get => fleet;
            set { if (fleet == value) return; fleet = value; SetVerticesDirty(); }
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var center = rectTransform.rect.center;
            if (!fleet) { Square(mesh, center, 7); return; }
            for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                    Square(mesh, center + new Vector2(x, y) * 4, 3);
        }

        private void Square(VertexHelper mesh, Vector2 center, float half)
        {
            int start = mesh.currentVertCount;
            Vertex(mesh, center + new Vector2(-half, -half));
            Vertex(mesh, center + new Vector2(-half, half));
            Vertex(mesh, center + new Vector2(half, half));
            Vertex(mesh, center + new Vector2(half, -half));
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }

        private void Vertex(VertexHelper mesh, Vector2 position)
        {
            var vertex = UIVertex.simpleVert;
            vertex.position = position;
            vertex.color = color;
            mesh.AddVert(vertex);
        }
    }
}
