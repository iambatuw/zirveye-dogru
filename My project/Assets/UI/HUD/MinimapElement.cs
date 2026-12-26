using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace ZirveyeDogru.UI
{
    [UxmlElement]
    public partial class MinimapElement : VisualElement
    {
        private readonly List<Vector2> _points = new List<Vector2>();
        private readonly List<Vector2> _checkpoints = new List<Vector2>();

        private Vector2 _minBounds;
        private Vector2 _maxBounds = Vector2.one;
        private Vector2 _playerPos;
        private float _playerYawDegrees;
        private float _progress01;
        private int _checkpointsPassed;
        private bool _hasPlayer;

        [UxmlAttribute]
        public Color RemainingTrackColor { get; set; } = new Color(0.761f, 0.804f, 0.847f, 1f);

        [UxmlAttribute]
        public Color CompletedTrackColor { get; set; } = new Color(0.298f, 0.769f, 0.604f, 1f);

        [UxmlAttribute]
        public Color TrackCasingColor { get; set; } = new Color(0.039f, 0.055f, 0.078f, 0.96f);

        [UxmlAttribute]
        public Color PlayerColor { get; set; } = new Color(0.949f, 0.416f, 0.188f, 1f);

        [UxmlAttribute]
        public Color CheckpointPassedColor { get; set; } = new Color(0.298f, 0.769f, 0.604f, 1f);

        [UxmlAttribute]
        public Color CheckpointUpcomingColor { get; set; } = new Color(0.957f, 0.965f, 0.973f, 1f);

        [UxmlAttribute]
        public Color SummitColor { get; set; } = new Color(0.949f, 0.416f, 0.188f, 1f);

        [UxmlAttribute]
        public Color CompassColor { get; set; } = new Color(0.761f, 0.804f, 0.847f, 0.82f);

        [UxmlAttribute]
        public float CasingWidth { get; set; } = 10f;

        [UxmlAttribute]
        public float TrackWidth { get; set; } = 5.5f;

        [UxmlAttribute]
        public float CheckpointRadius { get; set; } = 6f;

        [UxmlAttribute]
        public float SummitRadius { get; set; } = 11f;

        [UxmlAttribute]
        public float PlayerArrowSize { get; set; } = 12f;

        [UxmlAttribute]
        public float MapPadding { get; set; } = 18f;

        [UxmlAttribute]
        public bool ShowCompassLabel { get; set; } = true;

        private readonly Label _compassLabel;

        public MinimapElement()
        {
            pickingMode = PickingMode.Ignore;

            _compassLabel = new Label("K");
            _compassLabel.name = "hud-minimap-compass-k";
            _compassLabel.pickingMode = PickingMode.Ignore;
            _compassLabel.style.position = Position.Absolute;
            _compassLabel.style.top = 6f;
            _compassLabel.style.right = 8f;
            _compassLabel.style.fontSize = 18f;
            _compassLabel.style.unityFontStyleAndWeight = FontStyle.Bold;
            _compassLabel.style.color = CompassColor;
            _compassLabel.style.paddingLeft = 0f;
            _compassLabel.style.paddingRight = 0f;
            _compassLabel.style.paddingTop = 0f;
            _compassLabel.style.paddingBottom = 0f;
            _compassLabel.style.marginLeft = 0f;
            _compassLabel.style.marginRight = 0f;
            _compassLabel.style.marginTop = 0f;
            _compassLabel.style.marginBottom = 0f;
            Add(_compassLabel);

            RegisterCallback<AttachToPanelEvent>(OnAttachToPanel);
            generateVisualContent += OnGenerateVisualContent;
        }

        private void OnAttachToPanel(AttachToPanelEvent evt)
        {
            SyncCompassLabel();
        }

        public void SyncCompassLabel()
        {
            Label siblingCompass = null;
            if (parent != null)
            {
                siblingCompass = parent.Q<Label>(className: "hud-compass-n");
                if (ReferenceEquals(siblingCompass, _compassLabel))
                    siblingCompass = null;
            }

            if (siblingCompass != null)
            {
                siblingCompass.style.display = ShowCompassLabel ? DisplayStyle.Flex : DisplayStyle.None;
                _compassLabel.style.display = DisplayStyle.None;
            }
            else
            {
                _compassLabel.style.color = CompassColor;
                _compassLabel.style.display = ShowCompassLabel ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        public void SetCourseData(IReadOnlyList<Vector2> polyline, IReadOnlyList<Vector2> checkpointPositions)
        {
            _points.Clear();
            _checkpoints.Clear();

            if (polyline != null)
            {
                for (int i = 0; i < polyline.Count; i++)
                {
                    _points.Add(polyline[i]);
                }
            }

            if (checkpointPositions != null)
            {
                for (int i = 0; i < checkpointPositions.Count; i++)
                {
                    _checkpoints.Add(checkpointPositions[i]);
                }
            }

            RecalculateBounds();
            MarkDirtyRepaint();
        }

        public void SetCourseDataWorldXZ(IReadOnlyList<Vector3> polylineWorld, IReadOnlyList<Vector3> checkpointsWorld)
        {
            _points.Clear();
            _checkpoints.Clear();

            if (polylineWorld != null)
            {
                for (int i = 0; i < polylineWorld.Count; i++)
                {
                    Vector3 p = polylineWorld[i];
                    _points.Add(new Vector2(p.x, p.z));
                }
            }

            if (checkpointsWorld != null)
            {
                for (int i = 0; i < checkpointsWorld.Count; i++)
                {
                    Vector3 cp = checkpointsWorld[i];
                    _checkpoints.Add(new Vector2(cp.x, cp.z));
                }
            }

            RecalculateBounds();
            MarkDirtyRepaint();
        }

        public void UpdateProgress(Vector2 playerPosXZ, float playerYawDegrees, float progress01, int checkpointsPassed)
        {
            _playerPos = playerPosXZ;
            _playerYawDegrees = playerYawDegrees;
            _progress01 = Mathf.Clamp01(progress01);
            _checkpointsPassed = Mathf.Max(0, checkpointsPassed);
            _hasPlayer = true;
            MarkDirtyRepaint();
        }

        public void SetPreviewData()
        {
            var preview = new List<Vector2>
            {
                new Vector2(0f, 0f),
                new Vector2(0f, 180f),
                new Vector2(60f, 340f),
                new Vector2(180f, 430f),
                new Vector2(210f, 590f),
                new Vector2(110f, 690f),
                new Vector2(240f, 790f),
                new Vector2(150f, 920f),
                new Vector2(310f, 1020f),
                new Vector2(290f, 1180f)
            };

            var cps = new List<Vector2>
            {
                preview[2],
                preview[4],
                preview[6],
                preview[7],
                preview[8],
                preview[9]
            };

            SetCourseData(preview, cps);
            UpdateProgress(preview[4], 15f, 0.44f, 2);
        }

        private void RecalculateBounds()
        {
            if (_points.Count == 0 && _checkpoints.Count == 0)
            {
                _minBounds = Vector2.zero;
                _maxBounds = Vector2.one;
                return;
            }

            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);

            for (int i = 0; i < _points.Count; i++)
            {
                min = Vector2.Min(min, _points[i]);
                max = Vector2.Max(max, _points[i]);
            }

            for (int i = 0; i < _checkpoints.Count; i++)
            {
                min = Vector2.Min(min, _checkpoints[i]);
                max = Vector2.Max(max, _checkpoints[i]);
            }

            // Keep degenerate straight lines centered with nonzero span.
            if (max.x - min.x < 1f)
            {
                min.x -= 0.5f;
                max.x += 0.5f;
            }
            if (max.y - min.y < 1f)
            {
                min.y -= 0.5f;
                max.y += 0.5f;
            }

            _minBounds = min;
            _maxBounds = max;
        }

        private void OnGenerateVisualContent(MeshGenerationContext mgc)
        {
            Rect rect = contentRect;
            if (rect.width < 1f || rect.height < 1f || _points.Count < 2)
                return;

            float pad = Mathf.Min(MapPadding, Mathf.Min(rect.width, rect.height) * 0.25f);
            float drawW = Mathf.Max(1f, rect.width - pad * 2f);
            float drawH = Mathf.Max(1f, rect.height - pad * 2f);

            float spanX = _maxBounds.x - _minBounds.x;
            float spanZ = _maxBounds.y - _minBounds.y;
            float scale = Mathf.Min(drawW / spanX, drawH / spanZ);

            float usedW = spanX * scale;
            float usedH = spanZ * scale;
            float offsetX = rect.x + pad + (drawW - usedW) * 0.5f;
            float offsetY = rect.y + pad + (drawH - usedH) * 0.5f;

            Vector2 ToCanvas(Vector2 worldXZ)
            {
                float px = offsetX + (worldXZ.x - _minBounds.x) * scale;
                // Invert Z so world forward (+Z) points upward on the minimap.
                float py = offsetY + (_maxBounds.y - worldXZ.y) * scale;
                return new Vector2(px, py);
            }

            Painter2D painter = mgc.painter2D;
            painter.lineCap = LineCap.Round;
            painter.lineJoin = LineJoin.Round;

            float casingWidth = Mathf.Max(CasingWidth, TrackWidth);

            // Road dark backing casing for legibility over snow, bright asphalt, and overlapping hairpins.
            painter.BeginPath();
            painter.lineWidth = casingWidth;
            painter.strokeColor = TrackCasingColor;
            TracePolyline(painter, 0, _points.Count - 1, ToCanvas);
            painter.Stroke();

            // Remaining track line.
            painter.BeginPath();
            painter.lineWidth = TrackWidth;
            painter.strokeColor = RemainingTrackColor;
            TracePolyline(painter, 0, _points.Count - 1, ToCanvas);
            painter.Stroke();

            // Completed track overlay interpolated smoothly along the polyline.
            float exactIndex = Mathf.Clamp(_progress01 * (_points.Count - 1), 0f, _points.Count - 1);
            int wholeIndex = Mathf.FloorToInt(exactIndex);
            float frac = exactIndex - wholeIndex;
            if (exactIndex > 0.001f)
            {
                painter.BeginPath();
                painter.lineWidth = TrackWidth;
                painter.strokeColor = CompletedTrackColor;
                TracePolyline(painter, 0, wholeIndex, ToCanvas);
                if (frac > 0.001f && wholeIndex + 1 < _points.Count)
                {
                    Vector2 interp = Vector2.Lerp(_points[wholeIndex], _points[wholeIndex + 1], frac);
                    painter.LineTo(ToCanvas(interp));
                }
                painter.Stroke();
            }

            // Start line square marker.
            Vector2 startPt = ToCanvas(_points[0]);
            painter.BeginPath();
            painter.fillColor = TrackCasingColor;
            DrawSquare(painter, startPt, 6.2f);
            painter.Fill();
            painter.BeginPath();
            painter.fillColor = CheckpointUpcomingColor;
            DrawSquare(painter, startPt, 4.2f);
            painter.Fill();

            // Intermediate checkpoints (crisp white upcoming / emerald passed diamonds).
            for (int i = 0; i < _checkpoints.Count; i++)
            {
                bool isSummit = i == _checkpoints.Count - 1;
                if (isSummit)
                    continue;

                Vector2 cp = ToCanvas(_checkpoints[i]);
                bool passed = i < _checkpointsPassed;

                painter.BeginPath();
                painter.fillColor = TrackCasingColor;
                DrawDiamond(painter, cp, CheckpointRadius + 2.2f);
                painter.Fill();

                painter.BeginPath();
                painter.fillColor = passed ? CheckpointPassedColor : CheckpointUpcomingColor;
                DrawDiamond(painter, cp, CheckpointRadius);
                painter.Fill();
            }

            // Summit triangular peak marker at end of polyline.
            Vector2 summitPt = _checkpoints.Count > 0
                ? ToCanvas(_checkpoints[_checkpoints.Count - 1])
                : ToCanvas(_points[_points.Count - 1]);

            painter.BeginPath();
            painter.fillColor = TrackCasingColor;
            DrawTriangle(painter, summitPt, SummitRadius + 3.0f, 0f);
            painter.Fill();

            painter.BeginPath();
            painter.fillColor = _checkpointsPassed >= _checkpoints.Count && _checkpoints.Count > 0
                ? CheckpointPassedColor
                : SummitColor;
            DrawTriangle(painter, summitPt, SummitRadius, 0f);
            painter.Fill();

            // Player directional chevron arrow (dark casing + white-outlined orange fill).
            if (_hasPlayer)
            {
                Vector2 carPt = ToCanvas(_playerPos);
                float yawRad = _playerYawDegrees * Mathf.Deg2Rad;

                painter.BeginPath();
                painter.fillColor = TrackCasingColor;
                DrawCarArrow(painter, carPt, yawRad, PlayerArrowSize + 2.6f);
                painter.Fill();

                painter.BeginPath();
                painter.fillColor = PlayerColor;
                painter.strokeColor = CheckpointUpcomingColor;
                painter.lineWidth = 2.0f;
                DrawCarArrow(painter, carPt, yawRad, PlayerArrowSize);
                painter.Fill();
                painter.Stroke();
            }
        }

        private void TracePolyline(Painter2D painter, int startIndex, int endIndex, System.Func<Vector2, Vector2> toCanvas)
        {
            painter.MoveTo(toCanvas(_points[startIndex]));
            for (int i = startIndex + 1; i <= endIndex; i++)
            {
                painter.LineTo(toCanvas(_points[i]));
            }
        }

        private static void DrawSquare(Painter2D painter, Vector2 center, float half)
        {
            painter.MoveTo(new Vector2(center.x - half, center.y - half));
            painter.LineTo(new Vector2(center.x + half, center.y - half));
            painter.LineTo(new Vector2(center.x + half, center.y + half));
            painter.LineTo(new Vector2(center.x - half, center.y + half));
            painter.ClosePath();
        }

        private static void DrawDiamond(Painter2D painter, Vector2 center, float radius)
        {
            painter.MoveTo(new Vector2(center.x, center.y - radius));
            painter.LineTo(new Vector2(center.x + radius, center.y));
            painter.LineTo(new Vector2(center.x, center.y + radius));
            painter.LineTo(new Vector2(center.x - radius, center.y));
            painter.ClosePath();
        }

        private static void DrawTriangle(Painter2D painter, Vector2 center, float radius, float angleRad)
        {
            Vector2 fwd = new Vector2(Mathf.Sin(angleRad), -Mathf.Cos(angleRad));
            Vector2 right = new Vector2(Mathf.Cos(angleRad), Mathf.Sin(angleRad));

            painter.MoveTo(center + fwd * radius);
            painter.LineTo(center - fwd * (radius * 0.7f) + right * (radius * 0.85f));
            painter.LineTo(center - fwd * (radius * 0.7f) - right * (radius * 0.85f));
            painter.ClosePath();
        }

        private static void DrawCarArrow(Painter2D painter, Vector2 center, float yawRad, float size)
        {
            Vector2 fwd = new Vector2(Mathf.Sin(yawRad), -Mathf.Cos(yawRad));
            Vector2 right = new Vector2(Mathf.Cos(yawRad), Mathf.Sin(yawRad));

            painter.MoveTo(center + fwd * size);
            painter.LineTo(center - fwd * (size * 0.75f) + right * (size * 0.68f));
            painter.LineTo(center - fwd * (size * 0.35f));
            painter.LineTo(center - fwd * (size * 0.75f) - right * (size * 0.68f));
            painter.ClosePath();
        }
    }
}
