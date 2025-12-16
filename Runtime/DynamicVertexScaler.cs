using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using DigitalRubyShared;
using DNHper;
using UNIHper;
using UniRx;
using Unity.Mathematics;
using UnityEngine;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class DynamicVertexScaler : MonoBehaviour
{
    [Header("圆柱体参数")]
    [Tooltip("陶坯成品的总高度（米）")]
    public float height = 0.3f; // 罐子高度

    [Tooltip("初始外壁半径（米，影响整体体积）")]
    public float outerRadius = 0.1f; // 外半径

    [Tooltip("壁厚（米，决定内外半径差）")]
    public float thickness = 0.01f; // 壁厚

    [Tooltip("底部额外厚度（米，决定底盘厚实程度）")]
    public float bottomThickness = 0.02f; // 底部厚度

    [Tooltip("高度方向的网格切分数（越大越平滑）")]
    public int heightSegments = 60; // 高度分段数

    [Tooltip("周向的网格切分数（越大越圆润）")]
    public int radialSegments = 72; // 径向分段数

    [Header("顶部造型参数")]
    [Tooltip("顶部收口系数（0=不收口，越大收得越窄）")]
    [Range(0f, 0.5f)]
    public float topTaperAmount = 0.15f;

    [Tooltip("收口开始高度比例")]
    [Range(0.7f, 0.95f)]
    public float taperStartRatio = 0.85f;

    [Tooltip("顶部口沿圆角半径（相对于壁厚）")]
    [Range(0.3f, 2f)]
    public float topRoundness = 1.2f;

    [Tooltip("顶部圆角分段数")]
    [Range(3, 8)]
    public int topRoundSegments = 5;

    private Mesh mesh;
    private Vector3[] originalVertices;
    private Vector3[] vertices;
    public Vector3[] Vertices => vertices;
    private Vector3 center;

    [Header("交互参数")]
    [Tooltip("交互影响半径（米），决定一次操作波及范围")]
    public float brushSize = 0.03f;

    [Tooltip("自动旋转/交互旋转的速度系数")]
    public float rotateSpeed = 0.1f;

    [Tooltip("整体高度缩放限制（最小/最大倍数）")]
    public Vector2 verticalScaleClamp = new Vector2(0.75f, 1.35f);

    [Header("拉坯物理参数")]
    [Tooltip("缩放系数（直接控制变形幅度）")]
    public float scalerFactor = 0.0003f;

    [Tooltip("是否使用物理模拟（关闭后响应更直接）")]
    public bool usePhysicsSimulation = false;

    [Tooltip("物理模式-阻尼系数")]
    [Range(0.1f, 0.95f)]
    public float damping = 0.65f;

    [Tooltip("物理模式-速度衰减因子")]
    [Range(0.8f, 0.99f)]
    public float velocityDecay = 0.96f;

    [Tooltip("相邻层之间的连续性约束强度")]
    [Range(0f, 1f)]
    public float continuityStrength = 0.6f;

    [Tooltip("平滑迭代次数")]
    [Range(1, 5)]
    public int smoothIterations = 1;

    [Tooltip("力的衰减曲线陡峭程度")]
    [Range(1f, 4f)]
    public float falloffPower = 2f;

    [Tooltip("使用正弦波衰减（更自然的过渡）")]
    public bool useSineFalloff = true;

    [Tooltip("波形传播范围系数（影响距离之外的联动）")]
    [Range(1f, 3f)]
    public float wavePropagationRange = 2.0f;

    [Tooltip("曲率约束：限制相邻层半径差异（越小过渡越平滑）")]
    [Range(0.005f, 0.03f)]
    public float maxAdjacentRadiusDelta = 0.015f;

    [Tooltip("全局平滑强度（仅在交互后应用，避免持续收缩）")]
    [Range(0f, 0.5f)]
    public float globalSmoothStrength = 0.15f;

    // 模型的半径范围
    [Tooltip("允许的半径范围（米），防止过度收缩或膨胀")]
    public Vector2 radiusClamp = new Vector2(0.02f, 0.15f);

    [Header("材质设置")]
    [Tooltip("外壁材质（为空时会使用回退材质）")]
    public Material outerMaterial;

    [Tooltip("内壁材质（为空时使用外壁材质回退）")]
    public Material innerMaterial;

    [Tooltip("底面材质（为空时使用外壁材质回退）")]
    public Material bottomMaterial;

    [Header("动态约束参数")]
    [Tooltip("启用动态半径约束（拉伸后记录限制）")]
    public bool useDynamicConstraints = true;

    [Tooltip("约束衰减速度（越小保持越久）")]
    [Range(0.9f, 0.999f)]
    public float constraintDecay = 0.98f;

    [Tooltip("约束强度（影响收腰效果）")]
    [Range(0f, 1f)]
    public float constraintStrength = 0.8f;

    // 存储每层的动态半径约束
    private Dictionary<float, Vector2> layerRadiusConstraints = new Dictionary<float, Vector2>();

    Dictionary<float, List<(Vector3 pos, int id)>> groupedVertices =
        new Dictionary<float, List<(Vector3 pos, int id)>>();

    List<Vector3> rightEdgeVertices = new List<Vector3>();

    public Indexer EdgeIndexer = new Indexer();
    public bool CanInteract { get; set; } = true;
    public bool Rotate { get; set; } = false;

    private ReactiveProperty<Vector3> OnEdgePointUpdate = new ReactiveProperty<Vector3>();

    public IObservable<Vector3> OnEdgePointUpdateAsObservable()
    {
        return OnEdgePointUpdate.AsObservable();
    }

    Vector3[] defaultVertices = null;

    void Start()
    {
        GenerateCylinderMesh();
        SetupMaterial();
        SetupInteraction();
    }

    void SetupMaterial()
    {
        var renderer = GetComponent<MeshRenderer>();
        if (renderer == null)
        {
            return;
        }

        Material fallback = outerMaterial ?? innerMaterial ?? bottomMaterial;
        if (fallback == null)
        {
            Shader shader = Shader.Find("Custom/DoubleSided");
            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            if (shader != null)
            {
                fallback = new Material(shader);
                fallback.color = Color.white;
            }
        }

        if (fallback == null)
        {
            Debug.LogWarning("无法找到可用材质，MeshRenderer 将保持已有设置");
            return;
        }

        Material[] materials = new Material[3];
        materials[0] = outerMaterial ?? fallback;
        materials[1] = innerMaterial ?? fallback;
        materials[2] = bottomMaterial ?? fallback;
        renderer.sharedMaterials = materials;
    }

    /// <summary>
    /// 生成镂空圆柱体网格（顶部开口）
    /// </summary>
    void GenerateCylinderMesh()
    {
        mesh = new Mesh();
        mesh.name = "Dynamic Cylinder";

        List<Vector3> verticesList = new List<Vector3>();
        List<int> outerTriangles = new List<int>();
        List<int> innerTriangles = new List<int>();
        List<int> bottomTriangles = new List<int>();
        List<Vector2> uvList = new List<Vector2>();
        List<Vector3> normalsList = new List<Vector3>();

        float innerRadius = outerRadius - thickness;
        int radialColumns = radialSegments + 1; // 额外重复一列用于UV无缝衔接

        // 生成底面顶点（用于封闭底部，法线朝下）
        int bottomRingStart = verticesList.Count;
        for (int r = 0; r < radialSegments; r++)
        {
            float angle = (float)r / radialSegments * Mathf.PI * 2f;
            float cosAngle = Mathf.Cos(angle);
            float sinAngle = Mathf.Sin(angle);

            Vector3 bottomVertex = new Vector3(cosAngle * outerRadius, 0, sinAngle * outerRadius);
            verticesList.Add(bottomVertex);
            normalsList.Add(Vector3.down);
            uvList.Add(new Vector2((cosAngle + 1f) * 0.5f, (sinAngle + 1f) * 0.5f));
        }

        // 底面中心点
        int bottomCenterIndex = verticesList.Count;
        verticesList.Add(new Vector3(0, 0, 0));
        normalsList.Add(Vector3.down);
        uvList.Add(new Vector2(0.5f, 0.5f));

        // 生成侧壁顶点（从底部h=0到顶部）
        int sideVerticesStart = verticesList.Count;
        for (int h = 0; h <= heightSegments; h++)
        {
            float yPos = (h * height) / heightSegments;
            float vCoord = (float)h / heightSegments;

            // 计算顶部收口效果
            float radiusMultiplier = 1f;
            if (vCoord >= taperStartRatio)
            {
                float taperProgress = (vCoord - taperStartRatio) / (1f - taperStartRatio);
                // 使用平滑的曲线（sin函数）
                float curve = Mathf.Sin(taperProgress * Mathf.PI * 0.5f);
                radiusMultiplier = 1f - (topTaperAmount * curve);
            }

            float currentOuterRadius = outerRadius * radiusMultiplier;
            float currentInnerRadius = (outerRadius - thickness) * radiusMultiplier;

            for (int r = 0; r < radialColumns; r++)
            {
                float angle = (float)r / radialSegments * Mathf.PI * 2f;
                float cosAngle = Mathf.Cos(angle);
                float sinAngle = Mathf.Sin(angle);
                Vector3 radialDir = new Vector3(cosAngle, 0, sinAngle);

                // 外圈顶点（侧壁法线）
                Vector3 outerVertex = new Vector3(
                    cosAngle * currentOuterRadius,
                    yPos,
                    sinAngle * currentOuterRadius
                );
                verticesList.Add(outerVertex);
                normalsList.Add(radialDir); // 外圈法线朝外
                // UV：标准圆柱体展开，水平环绕一周，仅贴图一次
                float uCoord = (float)r / radialSegments;
                uvList.Add(new Vector2(uCoord, vCoord));

                // 内圈顶点（侧壁法线）
                // 底层内外圈都在y=0，形成平整的底部开口
                Vector3 innerVertex = new Vector3(
                    cosAngle * currentInnerRadius,
                    yPos,
                    sinAngle * currentInnerRadius
                );
                verticesList.Add(innerVertex);
                normalsList.Add(-radialDir); // 内圈法线朝内
                // 内圈UV：固定到纹理中心点，通常是纯色区域
                // 这样内壁显示为纯色，避免纹理拉伸问题
                uvList.Add(new Vector2(0.5f, 0.5f));
            }
        }

        int sideVertexCount = verticesList.Count;

        // 生成顶部圆润口沿（使用多段圆弧，从侧壁顶层延伸）
        int topEdgeStart = verticesList.Count;

        // 计算顶部的实际半径
        float topRadiusMultiplier = 1f - topTaperAmount;
        float topOuterRadius = outerRadius * topRadiusMultiplier;
        float topInnerRadius = (outerRadius - thickness) * topRadiusMultiplier;
        float edgeThickness = topOuterRadius - topInnerRadius;

        // 圆角半径（基于壁厚）
        float roundRadius = edgeThickness * topRoundness * 0.5f;

        // 为每个径向分段生成圆角顶点（外圈和内圈分别生成弧线）
        for (int r = 0; r < radialSegments; r++)
        {
            float angle = (float)r / radialSegments * Mathf.PI * 2f;
            float cosAngle = Mathf.Cos(angle);
            float sinAngle = Mathf.Sin(angle);
            Vector3 radialDir = new Vector3(cosAngle, 0, sinAngle);

            // 获取侧壁顶层的实际位置作为起点
            int topLayerStart = sideVerticesStart + heightSegments * radialColumns * 2;
            Vector3 topOuterVert = verticesList[topLayerStart + r * 2];
            Vector3 topInnerVert = verticesList[topLayerStart + r * 2 + 1];

            // 计算外圈和内圈的实际半径
            float actualOuterRadius = new Vector2(topOuterVert.x, topOuterVert.z).magnitude;
            float actualInnerRadius = new Vector2(topInnerVert.x, topInnerVert.z).magnitude;

            // 从第1段开始生成（第0段就是侧壁顶层顶点）
            for (int seg = 1; seg <= topRoundSegments; seg++)
            {
                float t = (float)seg / topRoundSegments;
                // 从 0° 到 90° 的圆弧（垂直向上弯曲）
                float arcAngle = t * Mathf.PI * 0.5f;

                // 随着角度增加，半径向内收缩，高度向上增加
                float inwardShrink = (1f - Mathf.Cos(arcAngle)) * roundRadius;
                float heightOffset = Mathf.Sin(arcAngle) * roundRadius;

                // 外圈圆角顶点（保持在外侧，逐渐向内向上弯曲）
                float outerSegmentRadius = actualOuterRadius - inwardShrink;
                Vector3 outerEdgeVertex = new Vector3(
                    cosAngle * outerSegmentRadius,
                    topOuterVert.y + heightOffset,
                    sinAngle * outerSegmentRadius
                );
                verticesList.Add(outerEdgeVertex);

                // 外圈法线（径向外+向上的混合）
                float normalRadialWeight = Mathf.Cos(arcAngle);
                float normalUpWeight = Mathf.Sin(arcAngle);
                Vector3 outerNormal = (
                    radialDir * normalRadialWeight + Vector3.up * normalUpWeight
                ).normalized;
                normalsList.Add(outerNormal);
                uvList.Add(new Vector2((float)r / radialSegments, 1f - t * 0.1f));

                // 内圈圆角顶点（保持在内侧，逐渐向内向上弯曲）
                float innerSegmentRadius = actualInnerRadius - inwardShrink;
                Vector3 innerEdgeVertex = new Vector3(
                    cosAngle * innerSegmentRadius,
                    topInnerVert.y + heightOffset,
                    sinAngle * innerSegmentRadius
                );
                verticesList.Add(innerEdgeVertex);

                // 内圈法线（径向内+向上的混合）
                Vector3 innerNormal = (
                    -radialDir * normalRadialWeight + Vector3.up * normalUpWeight
                ).normalized;
                normalsList.Add(innerNormal);
                uvList.Add(new Vector2((float)r / radialSegments, 1f - t * 0.1f));
            }
        }

        // 生成圆角三角形（连接侧壁顶层和圆角段）
        int lastSideRingStart = sideVerticesStart + heightSegments * radialColumns * 2;
        int vertsPerEdge = topRoundSegments * 2; // 每段包含外圈和内圈顶点
        for (int r = 0; r < radialSegments; r++)
        {
            int nextR = (r + 1) % radialSegments;

            // 侧壁顶部顶点（作为圆角起点）
            int sideOuter = lastSideRingStart + r * 2;
            int sideInner = sideOuter + 1;
            int sideOuterNext = lastSideRingStart + nextR * 2;
            int sideInnerNext = sideOuterNext + 1;

            // 连接侧壁顶层到圆角第一段
            int edge0Outer = topEdgeStart + r * vertsPerEdge;
            int edge0Inner = edge0Outer + 1;
            int edge0OuterNext = topEdgeStart + nextR * vertsPerEdge;
            int edge0InnerNext = edge0OuterNext + 1;

            // 外壁：侧壁外圈 → 圆角外圈第一段
            outerTriangles.Add(sideOuter);
            outerTriangles.Add(edge0Outer);
            outerTriangles.Add(sideOuterNext);

            outerTriangles.Add(sideOuterNext);
            outerTriangles.Add(edge0Outer);
            outerTriangles.Add(edge0OuterNext);

            // 内壁：侧壁内圈 → 圆角内圈第一段
            innerTriangles.Add(sideInner);
            innerTriangles.Add(sideInnerNext);
            innerTriangles.Add(edge0Inner);

            innerTriangles.Add(sideInnerNext);
            innerTriangles.Add(edge0InnerNext);
            innerTriangles.Add(edge0Inner);

            // 圆角段之间的三角形
            for (int seg = 0; seg < topRoundSegments - 1; seg++)
            {
                int currOuter = topEdgeStart + r * vertsPerEdge + seg * 2;
                int currInner = currOuter + 1;
                int nextOuter = currOuter + 2;
                int nextInner = nextOuter + 1;

                int currOuterNext = topEdgeStart + nextR * vertsPerEdge + seg * 2;
                int currInnerNext = currOuterNext + 1;
                int nextOuterNext = currOuterNext + 2;
                int nextInnerNext = nextOuterNext + 1;

                // 外壁三角形
                outerTriangles.Add(currOuter);
                outerTriangles.Add(nextOuter);
                outerTriangles.Add(currOuterNext);

                outerTriangles.Add(currOuterNext);
                outerTriangles.Add(nextOuter);
                outerTriangles.Add(nextOuterNext);

                // 内壁三角形
                innerTriangles.Add(currInner);
                innerTriangles.Add(currInnerNext);
                innerTriangles.Add(nextInner);

                innerTriangles.Add(currInnerNext);
                innerTriangles.Add(nextInnerNext);
                innerTriangles.Add(nextInner);
            }

            // 顶盖三角形（连接最后一段的外圈和内圈）
            int lastOuter = topEdgeStart + r * vertsPerEdge + (topRoundSegments - 1) * 2;
            int lastInner = lastOuter + 1;
            int lastOuterNext = topEdgeStart + nextR * vertsPerEdge + (topRoundSegments - 1) * 2;
            int lastInnerNext = lastOuterNext + 1;

            outerTriangles.Add(lastOuter);
            outerTriangles.Add(lastInner);
            outerTriangles.Add(lastOuterNext);

            innerTriangles.Add(lastOuterNext);
            innerTriangles.Add(lastInner);
            innerTriangles.Add(lastInnerNext);
        }

        // 生成侧壁三角形
        int vertsPerRing = radialColumns * 2;

        for (int h = 0; h < heightSegments; h++)
        {
            for (int r = 0; r < radialSegments; r++)
            {
                int current = sideVerticesStart + h * vertsPerRing + r * 2;
                int next = current + 2;
                int currentUp = current + vertsPerRing;
                int nextUp = next + vertsPerRing;

                // 外壁
                outerTriangles.Add(current);
                outerTriangles.Add(currentUp);
                outerTriangles.Add(next);

                outerTriangles.Add(next);
                outerTriangles.Add(currentUp);
                outerTriangles.Add(nextUp);

                // 内壁
                innerTriangles.Add(current + 1);
                innerTriangles.Add(next + 1);
                innerTriangles.Add(currentUp + 1);

                innerTriangles.Add(next + 1);
                innerTriangles.Add(nextUp + 1);
                innerTriangles.Add(currentUp + 1);
            }
        }

        // 底面三角形（从中心点到外圈，法线朝下）
        for (int r = 0; r < radialSegments; r++)
        {
            int current = bottomRingStart + r;
            int next = bottomRingStart + ((r + 1) % radialSegments);

            // 三角形扇形：从中心点到外圈（顺时针，法线朝下）
            bottomTriangles.Add(bottomCenterIndex);
            bottomTriangles.Add(next);
            bottomTriangles.Add(current);
        }

        // 应用到Mesh
        mesh.vertices = verticesList.ToArray();
        mesh.subMeshCount = 3;
        mesh.SetTriangles(outerTriangles, 0);
        mesh.SetTriangles(innerTriangles, 1);
        mesh.SetTriangles(bottomTriangles, 2);
        mesh.uv = uvList.ToArray();
        mesh.normals = normalsList.ToArray();
        mesh.RecalculateBounds();

        GetComponent<MeshFilter>().mesh = mesh;

        // 初始化顶点数据
        originalVertices = mesh.vertices;
        defaultVertices = (Vector3[])originalVertices.Clone();
        vertices = (Vector3[])originalVertices.Clone();
        center = CalculateMeshCenter(originalVertices);

        // 按Y轴分组顶点（包含所有侧壁顶点，包括底层，排除顶部圆角）
        // 侧壁顶点从sideVerticesStart开始，到sideVertexCount结束
        int uniquePerRing = radialSegments * 2;
        int sideStart = sideVerticesStart; // 侧壁起始位置
        groupedVertices = vertices
            .WithIndex()
            .Where(
                _vertex =>
                    _vertex.index >= sideStart // 从侧壁底层开始，包括底层
                    && _vertex.index < sideVertexCount // 到侧壁结束
                    && (((_vertex.index - sideStart + vertsPerRing) % vertsPerRing) < uniquePerRing) // 排除接缝重复列
            )
            .GroupBy(_vertex => _vertex.item.y)
            .OrderBy(_group => _group.Key)
            .ToDictionary(
                _group => _group.Key,
                _group => _group.ToList().Select(_vertex => (_vertex.item, _vertex.index)).ToList()
            );

        FindRightEdge();
        EdgeIndexer.SetMax(rightEdgeVertices.Count - 1);
    }

    void SetupInteraction()
    {
        Observable
            .Interval(TimeSpan.FromMilliseconds(20))
            .Subscribe(_ =>
            {
                if (rightEdgeVertices.Count > 0)
                {
                    OnEdgePointUpdate.Value = rightEdgeVertices[EdgeIndexer.Next()];
                }
            })
            .AddTo(this);

        PanGestureRecognizer panGesture = new PanGestureRecognizer();

        int state = 0; // 0未确定 1横向 2纵向
        panGesture.StateUpdated += gesture =>
        {
            if (gesture.State == GestureRecognizerState.Began)
            {
                state = 0;
            }

            if (gesture.State == GestureRecognizerState.Executing)
            {
                if (CanInteract == false)
                    return;

                if (state == 0)
                {
                    if (Mathf.Abs(gesture.DeltaX) < 0.01f && Mathf.Abs(gesture.DeltaY) < 0.01f)
                        return;

                    if (Mathf.Abs(gesture.DeltaX) > Mathf.Abs(gesture.DeltaY))
                    {
                        state = 1; // 横向拖动
                    }
                    else
                    {
                        state = 2; // 纵向拖动
                    }
                }

                if (state == 1)
                {
                    var _reverse = gesture.FocusX < Screen.width / 2 ? -1 : 1;
                    Ray interactionRay = Camera.main.ScreenPointToRay(
                        new Vector3(gesture.FocusX, gesture.FocusY, 0)
                    );
                    Plane interactionPlane = new Plane(transform.forward, transform.position);
                    if (interactionPlane.Raycast(interactionRay, out float enter))
                    {
                        Vector3 hitPoint = interactionRay.GetPoint(enter);
                        Vector3 localPos = transform.InverseTransformPoint(hitPoint);
                        var delta = gesture.DeltaX * scalerFactor * _reverse;
                        ScaleSelectedVertices(delta, localPos);
                    }
                }
                else
                {
                    var _deltaY = gesture.DeltaY * 0.002f;
                    var _scale = transform.localScale;
                    _scale.y += _deltaY;
                    _scale.y = Mathf.Clamp(_scale.y, verticalScaleClamp.x, verticalScaleClamp.y);
                    transform.localScale = _scale;
                }
            }
        };

        FingersScript.Instance.AddGesture(panGesture);
    }

    public Vector3 RandomPoint()
    {
        var _pointID = UnityEngine.Random.Range(0, vertices.Length);
        return transform.TransformPoint(vertices[_pointID]);
    }

    public IObservable<Vector3> MoveWithRightEdge()
    {
        FindRightEdge();
        EdgeIndexer.SetValueAndForceNotify(0);
        return OnEdgePointUpdateAsObservable()
            .TakeUntil(EdgeIndexer.OnValueChangedToMaxAsObservable());
    }

    public void SetVertices(Vector3[] vertices)
    {
        originalVertices = vertices;
        this.vertices = (Vector3[])originalVertices.Clone();
        center = CalculateMeshCenter(originalVertices);
        groupedVertices = originalVertices
            .WithIndex()
            .GroupBy(_vertex => _vertex.item.y)
            .OrderBy(_group => _group.Key)
            .ToDictionary(
                _group => _group.Key,
                _group => _group.ToList().Select(_vertex => (_vertex.item, _vertex.index)).ToList()
            );
        mesh.SetVertices(originalVertices);
        // 不调用 RecalculateNormals()，保留原始法线
        mesh.RecalculateBounds();
    }

    public void ResetToDefaultVertices()
    {
        SetVertices(defaultVertices);
        // 清除动态约束
        layerRadiusConstraints.Clear();
        transform.localScale = Vector3.one;
    }

    public void ApplyStretchAtWorldPoint(float radialDelta, Vector3 worldPoint)
    {
        if (!CanInteract || Mathf.Abs(radialDelta) < 0.000001f)
            return;

        if (!TryResolveTargetHeightFromWorld(worldPoint, out float targetY))
            return;

        ScaleSelectedVertices(radialDelta, new Vector3(0f, targetY, 0f));
    }

    public void ApplyThicknessDeltaAtHeight(float radialDelta, float heightFactor)
    {
        if (!CanInteract || Mathf.Abs(radialDelta) < 0.000001f)
            return;

        if (!TryResolveTargetHeight(heightFactor, out float targetY))
            return;

        ScaleSelectedVertices(radialDelta, new Vector3(0f, targetY, 0f));
    }

    public void ApplyVerticalScale(float delta)
    {
        if (Mathf.Abs(delta) < 0.000001f)
            return;

        Vector3 currentScale = transform.localScale;
        currentScale.y = Mathf.Clamp(
            currentScale.y + delta,
            verticalScaleClamp.x,
            verticalScaleClamp.y
        );
        transform.localScale = currentScale;
    }

    public void ApplyHeightDelta(float delta)
    {
        if (!CanInteract)
            return;
        ApplyVerticalScale(delta);
    }

    public bool TryGetHeightFactorFromWorldPoint(Vector3 worldPoint, out float heightFactor)
    {
        heightFactor = 0f;
        if (!TryGetLayerBounds(out float minY, out float maxY))
            return false;

        Vector3 localPos = transform.InverseTransformPoint(worldPoint);
        float clampedY = Mathf.Clamp(localPos.y, minY, maxY);
        heightFactor = Mathf.InverseLerp(minY, maxY, clampedY);
        return true;
    }

    public bool TryGetSurfacePoint(float heightFactor, out Vector3 worldPoint)
    {
        worldPoint = Vector3.zero;
        if (groupedVertices == null || groupedVertices.Count == 0)
            return false;

        if (!TryResolveTargetHeight(heightFactor, out float targetY))
            return false;

        var closestLayer = groupedVertices.OrderBy(kv => Mathf.Abs(kv.Key - targetY)).First();

        if (closestLayer.Value == null || closestLayer.Value.Count == 0)
            return false;

        var outerVertex = closestLayer.Value
            .OrderByDescending(v => new Vector2(v.pos.x, v.pos.z).sqrMagnitude)
            .First();

        worldPoint = transform.TransformPoint(outerVertex.pos);
        return true;
    }

    private bool TryResolveTargetHeightFromWorld(Vector3 worldPoint, out float targetY)
    {
        targetY = 0f;
        if (!TryGetLayerBounds(out float minY, out float maxY))
            return false;

        Vector3 localPos = transform.InverseTransformPoint(worldPoint);
        float clampedY = Mathf.Clamp(localPos.y, minY, maxY);
        targetY = clampedY;
        return true;
    }

    private bool TryResolveTargetHeight(float heightFactor, out float targetY)
    {
        targetY = 0f;
        if (!TryGetLayerBounds(out float minY, out float maxY))
            return false;

        targetY = Mathf.Lerp(minY, maxY, Mathf.Clamp01(heightFactor));
        return true;
    }

    private bool TryGetLayerBounds(out float minY, out float maxY)
    {
        minY = maxY = 0f;
        if (groupedVertices == null || groupedVertices.Count == 0)
        {
            return false;
        }

        minY = groupedVertices.Keys.Min();
        maxY = groupedVertices.Keys.Max();
        if (Mathf.Approximately(minY, maxY))
        {
            maxY = minY + Mathf.Epsilon;
        }

        return true;
    }

    public void SaveVertices(string key)
    {
        key = Path.Combine(Application.streamingAssetsPath, key + ".data");
        Vector3ListBinarySerializer.Save(key, vertices.ToList());
    }

    public List<Vector3> LoadVertices(string key)
    {
        key = Path.Combine(Application.streamingAssetsPath, key + ".data");
        return Vector3ListBinarySerializer.Load(key);
    }

    public void FindRightEdge()
    {
        // 动态查找右边缘顶点
        var _rightEdgeIDs = groupedVertices
            .Select(
                _group =>
                    _group.Value
                        .Select(_ => (transform.TransformPoint(_.pos), _.id))
                        .OrderByDescending(_ => _.Item1.x)
                        .First()
            )
            .ToList();

        var _quat = Quaternion.Euler(new Vector3(-90, 0, 0));
        rightEdgeVertices = _rightEdgeIDs
            .Select(_ => CustomTransformPoint(transform, vertices[_.id], _quat))
            .ToList();

        EdgeIndexer.SetMax(rightEdgeVertices.Count - 1);
    }

    Vector3 CustomTransformPoint(Transform t, Vector3 localPoint, Quaternion customRotation)
    {
        Vector3 scaled = Vector3.Scale(localPoint, t.localScale);
        Vector3 rotated = customRotation * scaled;
        Vector3 worldPoint = t.position + rotated;
        return worldPoint;
    }

    public List<Vector3> GetRightEdgeVertices()
    {
        Dictionary<float, List<(Vector3 pos, int id)>> _groupedVertices = vertices
            .WithIndex()
            .GroupBy(_vertex => _vertex.item.y)
            .OrderBy(_group => _group.Key)
            .ToDictionary(
                _group => _group.Key,
                _group => _group.ToList().Select(_vertex => (_vertex.item, _vertex.index)).ToList()
            );

        var _rightEdgeVertices = _groupedVertices
            .Select(_group => _group.Value.Select(_ => transform.TransformPoint(_.pos)).ToList())
            .Select(_list => _list.OrderByDescending(_ => _.x).First())
            .OrderByDescending(_ => _.x)
            .ToList();

        return _rightEdgeVertices;
    }

    public List<int> GetRightEdgeIndexes()
    {
        return groupedVertices
            .Select(
                _group =>
                    _group.Value
                        .Select(_ => (transform.TransformPoint(_.pos), _.id))
                        .OrderByDescending(_ => _.Item1.x)
                        .First()
                        .id
            )
            .ToList();
    }

    void Update()
    {
        if (Rotate)
            transform.Rotate(Vector3.up * rotateSpeed);

        // 动态约束逐渐衰减回全局范围
        if (useDynamicConstraints && layerRadiusConstraints.Count > 0)
        {
            var keys = layerRadiusConstraints.Keys.ToList();
            foreach (var layerY in keys)
            {
                var constraint = layerRadiusConstraints[layerY];

                // 最小值逐渐降低，最大值逐渐升高（回归全局范围）
                constraint.x = Mathf.Lerp(constraint.x, radiusClamp.x, 1f - constraintDecay);
                constraint.y = Mathf.Lerp(constraint.y, radiusClamp.y, 1f - constraintDecay);

                layerRadiusConstraints[layerY] = constraint;

                // 如果已经基本回归全局范围，移除该约束
                if (
                    Mathf.Abs(constraint.x - radiusClamp.x) < 0.001f
                    && Mathf.Abs(constraint.y - radiusClamp.y) < 0.001f
                )
                {
                    layerRadiusConstraints.Remove(layerY);
                }
            }
        }

        if (Input.GetKeyDown(KeyCode.R) && Input.GetKey(KeyCode.LeftControl))
        {
            Debug.Log("重置模型");
            ResetToDefaultVertices();
        }

        if (Input.GetKeyDown(KeyCode.S) && Input.GetKey(KeyCode.LeftControl))
        {
            Debug.Log("保存顶点数据");
            SaveVertices("custom_" + System.DateTime.Now.ToString("yyyyMMdd_HHmmss"));
        }
    }

    /// <summary>
    /// 缩放选中的顶点（直接位移模式）
    /// </summary>
    void ScaleSelectedVertices(float factor, Vector3 touchPos)
    {
        if (Mathf.Abs(factor) < 0.0001f)
            return;

        float touchHeight = touchPos.y;

        // 1. 扩大影响范围，让更多层参与联动
        float extendedBrushSize = brushSize * wavePropagationRange;
        var affectedLayers = groupedVertices.Keys
            .Where(y => Mathf.Abs(y - touchHeight) < extendedBrushSize)
            .OrderBy(y => y)
            .ToList();

        if (affectedLayers.Count == 0)
            return;

        // 1.5 检测并修正凹陷和凸起（优先处理，多次迭代）
        for (int i = 0; i < 5; i++) // 迭代5次，强力平滑
        {
            DetectAndFixConcavity(affectedLayers);
        }

        // 2. 计算每层的直接半径变化（使用正弦波衰减）
        var layerRadiusChanges = new Dictionary<float, float>();

        foreach (var layerY in affectedLayers)
        {
            float distance = Mathf.Abs(layerY - touchHeight);
            float normalizedDist = Mathf.Clamp01(distance / extendedBrushSize);

            float falloff;
            if (useSineFalloff)
            {
                // 正弦波衰减：平滑的钟型曲线
                falloff = Mathf.Cos(normalizedDist * Mathf.PI * 0.5f);
                falloff = Mathf.Pow(falloff, falloffPower * 0.5f);
            }
            else
            {
                // 传统幂函数衰减
                falloff = Mathf.Pow(1f - normalizedDist, falloffPower);
            }

            // 底部层减小变形，保持更多独立性
            float bottomProtection = 1f;
            if (layerY < height * 0.25f) // 底部25%的高度
            {
                float bottomPercent = layerY / (height * 0.25f);
                bottomProtection = Mathf.Lerp(0.3f, 1f, bottomPercent); // 最底部只有30%的变形
            }

            layerRadiusChanges[layerY] = factor * falloff * bottomProtection;
        }

        // 3. 应用连续性约束（多层混合使用正弦波权重）
        for (int iter = 0; iter < smoothIterations; iter++)
        {
            var smoothedChanges = new Dictionary<float, float>();

            for (int i = 0; i < affectedLayers.Count; i++)
            {
                var layerY = affectedLayers[i];
                float change = layerRadiusChanges[layerY];
                float weightSum = 1f;

                // 底部层跳过混合，保持独立性
                bool isBottomLayer = layerY < height * 0.1f;
                if (isBottomLayer)
                {
                    smoothedChanges[layerY] = change;
                    continue;
                }

                // 与相邻层混合（减少范围避免过度平滑）
                int neighborRange = 2;
                for (int offset = 1; offset <= neighborRange; offset++)
                {
                    float distWeight = Mathf.Cos((float)offset / neighborRange * Mathf.PI * 0.5f);
                    distWeight *= continuityStrength * 0.7f; // 降低混合强度

                    if (i - offset >= 0)
                    {
                        var prevY = affectedLayers[i - offset];
                        change += layerRadiusChanges[prevY] * distWeight;
                        weightSum += distWeight;
                    }
                    if (i + offset < affectedLayers.Count)
                    {
                        var nextY = affectedLayers[i + offset];
                        change += layerRadiusChanges[nextY] * distWeight;
                        weightSum += distWeight;
                    }
                }

                smoothedChanges[layerY] = change / weightSum;
            }

            // 更新变化值
            foreach (var layerY in affectedLayers)
            {
                layerRadiusChanges[layerY] = smoothedChanges[layerY];
            }
        }

        // 4. 直接应用半径变化到顶点
        foreach (var layerY in affectedLayers)
        {
            center.y = layerY;
            var vertices = groupedVertices[layerY];
            float radiusChange = layerRadiusChanges[layerY];

            // 分离内外壁
            var avgRadius = vertices.Average(v => (v.pos - center).magnitude);
            var outerVerts = vertices.Where(v => (v.pos - center).magnitude > avgRadius).ToList();
            var innerVerts = vertices.Where(v => (v.pos - center).magnitude <= avgRadius).ToList();

            if (outerVerts.Count == 0 || innerVerts.Count == 0)
                continue;

            // 计算新的外壁半径
            float currentOuterRadius = outerVerts.Average(v => (v.pos - center).magnitude);
            float newOuterRadius = currentOuterRadius + radiusChange;

            // 应用动态约束
            if (useDynamicConstraints)
            {
                // 获取或初始化该层的约束
                if (!layerRadiusConstraints.ContainsKey(layerY))
                {
                    layerRadiusConstraints[layerY] = new Vector2(radiusClamp.x, radiusClamp.y);
                }

                Vector2 localConstraint = layerRadiusConstraints[layerY];

                // 根据变形方向更新约束
                if (radiusChange > 0.0001f) // 向外拉伸
                {
                    // 提高该层的最小半径限制（防止回缩太多）
                    float newMin = Mathf.Lerp(
                        localConstraint.x,
                        newOuterRadius * 0.85f,
                        constraintStrength
                    );
                    localConstraint.x = Mathf.Max(localConstraint.x, newMin);
                    localConstraint.x = Mathf.Clamp(
                        localConstraint.x,
                        radiusClamp.x,
                        radiusClamp.y
                    );
                }
                else if (radiusChange < -0.0001f) // 向内挤压
                {
                    // 降低该层的最大半径限制（防止反弹太多）
                    float newMax = Mathf.Lerp(
                        localConstraint.y,
                        newOuterRadius * 1.15f,
                        constraintStrength
                    );
                    localConstraint.y = Mathf.Min(localConstraint.y, newMax);
                    localConstraint.y = Mathf.Clamp(
                        localConstraint.y,
                        radiusClamp.x,
                        radiusClamp.y
                    );
                }

                layerRadiusConstraints[layerY] = localConstraint;

                // 应用局部约束
                newOuterRadius = Mathf.Clamp(newOuterRadius, localConstraint.x, localConstraint.y);
            }
            else
            {
                // 使用全局约束
                newOuterRadius = Mathf.Clamp(newOuterRadius, radiusClamp.x, radiusClamp.y);
            }

            // 内壁保持厚度
            float newInnerRadius = newOuterRadius - thickness;
            newInnerRadius = Mathf.Max(newInnerRadius, radiusClamp.x * 0.5f);

            // 应用新位置
            var updatedOuter = outerVerts
                .Select(v =>
                {
                    var dir = (v.pos - center).normalized;
                    v.pos = center + dir * newOuterRadius;
                    return v;
                })
                .ToList();

            var updatedInner = innerVerts
                .Select(v =>
                {
                    var dir = (v.pos - center).normalized;
                    v.pos = center + dir * newInnerRadius;
                    return v;
                })
                .ToList();

            groupedVertices[layerY] = updatedOuter.Concat(updatedInner).ToList();
        }

        // 5. 应用曲率约束（防止相邻层差异过大）
        if (maxAdjacentRadiusDelta > 0.001f)
        {
            ApplyCurvatureConstraint(affectedLayers);
        }

        // 6. 最后进行一次轻度平滑，消除残留波纹
        DetectAndFixConcavity(affectedLayers);

        // 7. 应用到网格
        UpdateMeshFromGroupedVertices();
    }

    /// <summary>
    /// 检测并修正凹陷和凸起：使用更大范围的平滑，避免锯齿状波浪
    /// </summary>
    void DetectAndFixConcavity(List<float> affectedLayers)
    {
        var allLayers = groupedVertices.Keys.OrderBy(y => y).ToList();

        // 预先计算所有层的半径
        var layerRadii = new Dictionary<float, float>();
        foreach (var layerY in allLayers)
        {
            center.y = layerY;
            var verts = groupedVertices[layerY];
            var avgRadius = verts.Average(v => (v.pos - center).magnitude);
            var outerVerts = verts.Where(v => (v.pos - center).magnitude > avgRadius).ToList();
            if (outerVerts.Count > 0)
            {
                layerRadii[layerY] = outerVerts.Average(v => (v.pos - center).magnitude);
            }
        }

        // 使用更大范围的滑动窗口平滑
        for (int i = 2; i < allLayers.Count - 2; i++)
        {
            var layerY = allLayers[i];

            // 底部25%完全跳过平滑，避免跳变
            if (layerY < height * 0.25f)
                continue;

            center.y = layerY;
            var currVerts = groupedVertices[layerY];
            var avgRadius = currVerts.Average(v => (v.pos - center).magnitude);
            var outerVerts = currVerts.Where(v => (v.pos - center).magnitude > avgRadius).ToList();
            var innerVerts = currVerts.Where(v => (v.pos - center).magnitude <= avgRadius).ToList();

            if (outerVerts.Count == 0 || innerVerts.Count == 0)
                continue;

            float currRadius = layerRadii.ContainsKey(layerY)
                ? layerRadii[layerY]
                : outerVerts.Average(v => (v.pos - center).magnitude);

            // 使用5层的加权平均（当前层+前后各2层）
            float weightedSum = 0f;
            float totalWeight = 0f;

            for (int offset = -2; offset <= 2; offset++)
            {
                int idx = i + offset;
                if (idx >= 0 && idx < allLayers.Count && layerRadii.ContainsKey(allLayers[idx]))
                {
                    // 高斯权重：中心权重最大
                    float weight = Mathf.Exp(-offset * offset / 2f);
                    weightedSum += layerRadii[allLayers[idx]] * weight;
                    totalWeight += weight;
                }
            }

            float targetRadius = totalWeight > 0 ? weightedSum / totalWeight : currRadius;
            float radiusDiff = Mathf.Abs(currRadius - targetRadius);

            // 更激进的平滑：只要偏差超过很小的阈值就修正
            if (radiusDiff > maxAdjacentRadiusDelta * 0.3f)
            {
                // 动态修正强度：偏差越大修正越强
                float correctionStrength = Mathf.Clamp01(
                    radiusDiff / (maxAdjacentRadiusDelta * 2f)
                );
                correctionStrength = Mathf.Lerp(0.7f, 0.95f, correctionStrength); // 70%-95%修正

                center.y = layerY;
                float finalRadius = Mathf.Lerp(currRadius, targetRadius, correctionStrength);
                finalRadius = Mathf.Clamp(finalRadius, radiusClamp.x, radiusClamp.y);

                float newInnerRadius = finalRadius - thickness;
                newInnerRadius = Mathf.Max(newInnerRadius, radiusClamp.x * 0.5f);

                var updatedOuter = outerVerts
                    .Select(v =>
                    {
                        var dir = (v.pos - center).normalized;
                        v.pos = center + dir * finalRadius;
                        return v;
                    })
                    .ToList();

                var updatedInner = innerVerts
                    .Select(v =>
                    {
                        var dir = (v.pos - center).normalized;
                        v.pos = center + dir * newInnerRadius;
                        return v;
                    })
                    .ToList();

                groupedVertices[layerY] = updatedOuter.Concat(updatedInner).ToList();

                // 更新半径缓存
                layerRadii[layerY] = finalRadius;
            }
        }
    }

    /// <summary>
    /// 应用曲率约束：只修正极端突变，保留正常变形
    /// </summary>
    void ApplyCurvatureConstraint(List<float> affectedLayers)
    {
        if (affectedLayers.Count < 2)
            return;

        var allLayers = groupedVertices.Keys.OrderBy(y => y).ToList();

        // 只检查一次，避免过度平滑
        for (int i = 1; i < allLayers.Count - 1; i++)
        {
            var layerY = allLayers[i];
            var prevY = allLayers[i - 1];
            var nextY = allLayers[i + 1];

            // 跳过底部层的约束
            if (layerY < height * 0.1f)
                continue;

            center.y = layerY;
            var currVerts = groupedVertices[layerY];
            var currRadius = currVerts.Average(v => (v.pos - center).magnitude);

            center.y = prevY;
            var prevVerts = groupedVertices[prevY];
            var prevRadius = prevVerts.Average(v => (v.pos - center).magnitude);

            center.y = nextY;
            var nextVerts = groupedVertices[nextY];
            var nextRadius = nextVerts.Average(v => (v.pos - center).magnitude);

            // 计算相邻层差异
            float deltaPrev = Mathf.Abs(currRadius - prevRadius);
            float deltaNext = Mathf.Abs(currRadius - nextRadius);
            float maxDelta = Mathf.Max(deltaPrev, deltaNext);

            // 只在差异严重超标时才干预（提高阈值减少干预）
            if (maxDelta > maxAdjacentRadiusDelta * 2.0f)
            {
                // 轻微调整，不完全拉平
                float targetRadius = (prevRadius + nextRadius) / 2f;
                float blend = 0.2f; // 进一步降低混合比例，保留更多原始变形
                float newRadius = Mathf.Lerp(currRadius, targetRadius, blend);

                newRadius = Mathf.Clamp(newRadius, radiusClamp.x, radiusClamp.y);

                // 应用新半径
                center.y = layerY;
                var avgRadius = currVerts.Average(v => (v.pos - center).magnitude);
                var outerVerts = currVerts
                    .Where(v => (v.pos - center).magnitude > avgRadius)
                    .ToList();
                var innerVerts = currVerts
                    .Where(v => (v.pos - center).magnitude <= avgRadius)
                    .ToList();

                if (outerVerts.Count > 0 && innerVerts.Count > 0)
                {
                    float newInnerRadius = newRadius - thickness;
                    newInnerRadius = Mathf.Max(newInnerRadius, radiusClamp.x * 0.5f);

                    var updated = outerVerts
                        .Select(v =>
                        {
                            var dir = (v.pos - center).normalized;
                            v.pos = center + dir * newRadius;
                            return v;
                        })
                        .Concat(
                            innerVerts.Select(v =>
                            {
                                var dir = (v.pos - center).normalized;
                                v.pos = center + dir * newInnerRadius;
                                return v;
                            })
                        )
                        .ToList();

                    groupedVertices[layerY] = updated;
                }
            }
        }
    }

    /// <summary>
    /// 全局平滑：每帧轻微平滑整个模型，防止累积的不均匀
    /// </summary>
    void ApplyGlobalSmoothing()
    {
        var allLayers = groupedVertices.Keys.OrderBy(y => y).ToList();
        if (allLayers.Count < 3)
            return;

        var smoothedRadii = new Dictionary<float, float>();

        for (int i = 0; i < allLayers.Count; i++)
        {
            var layerY = allLayers[i];
            center.y = layerY;
            var currVerts = groupedVertices[layerY];
            float currRadius = currVerts.Average(v => (v.pos - center).magnitude);

            float smoothedRadius = currRadius;
            float weight = 1f;

            // 与相邻层混合
            if (i > 0)
            {
                center.y = allLayers[i - 1];
                var prevVerts = groupedVertices[allLayers[i - 1]];
                float prevRadius = prevVerts.Average(v => (v.pos - center).magnitude);
                smoothedRadius += prevRadius * globalSmoothStrength;
                weight += globalSmoothStrength;
            }
            if (i < allLayers.Count - 1)
            {
                center.y = allLayers[i + 1];
                var nextVerts = groupedVertices[allLayers[i + 1]];
                float nextRadius = nextVerts.Average(v => (v.pos - center).magnitude);
                smoothedRadius += nextRadius * globalSmoothStrength;
                weight += globalSmoothStrength;
            }

            smoothedRadii[layerY] = smoothedRadius / weight;
        }

        // 应用平滑后的半径
        foreach (var layerY in allLayers)
        {
            center.y = layerY;
            var currVerts = groupedVertices[layerY];
            float targetRadius = smoothedRadii[layerY];

            var avgRadius = currVerts.Average(v => (v.pos - center).magnitude);
            var outerVerts = currVerts.Where(v => (v.pos - center).magnitude > avgRadius).ToList();
            var innerVerts = currVerts.Where(v => (v.pos - center).magnitude <= avgRadius).ToList();

            if (outerVerts.Count > 0 && innerVerts.Count > 0)
            {
                float newInnerRadius = targetRadius - thickness;
                newInnerRadius = Mathf.Max(newInnerRadius, radiusClamp.x * 0.5f);

                var updated = outerVerts
                    .Select(v =>
                    {
                        var dir = (v.pos - center).normalized;
                        v.pos = center + dir * targetRadius;
                        return v;
                    })
                    .Concat(
                        innerVerts.Select(v =>
                        {
                            var dir = (v.pos - center).normalized;
                            v.pos = center + dir * newInnerRadius;
                            return v;
                        })
                    )
                    .ToList();

                groupedVertices[layerY] = updated;
            }
        }

        UpdateMeshFromGroupedVertices();
    }

    /// <summary>
    /// 将分组顶点数据应用到网格
    /// </summary>
    void UpdateMeshFromGroupedVertices()
    {
        var newVertices = new Vector3[vertices.Length];

        groupedVertices.SelectMany(g => g.Value).ForEach(item => newVertices[item.id] = item.pos);

        // 同步独立顶点（底面和顶面）
        int radialColumns = radialSegments + 1;
        int bottomRingStart = 0;
        int bottomCenterIndex = radialSegments;
        int sideVerticesStart = radialSegments + 1; // 底面顶点之后
        int vertsPerRing = radialColumns * 2;
        int topRingStart = sideVerticesStart + heightSegments * vertsPerRing;
        int sideVertexCount = sideVerticesStart + (heightSegments + 1) * vertsPerRing;
        int topEdgeStart = sideVertexCount;

        // 同步底面顶点：跟随侧壁底层外圈变形
        for (int r = 0; r < radialSegments; r++)
        {
            Vector3 bottomOuterPos = newVertices[sideVerticesStart + r * 2]; // 侧壁底层外圈
            newVertices[bottomRingStart + r] = bottomOuterPos; // 底面外圈与侧壁底层外圈位置相同
        }
        // 底面中心点固定在(0, 0, 0)
        newVertices[bottomCenterIndex] = Vector3.zero;

        // 确保缝合列与首列一致，避免UV接缝
        for (int h = 0; h <= heightSegments; h++)
        {
            int ringStart = sideVerticesStart + h * vertsPerRing;
            int seamOuterIndex = ringStart + radialSegments * 2;
            int seamInnerIndex = seamOuterIndex + 1;
            newVertices[seamOuterIndex] = newVertices[ringStart];
            newVertices[seamInnerIndex] = newVertices[ringStart + 1];
        }

        // 更新顶部圆角顶点（基于顶层侧壁的半径变化，外圈和内圈分别更新）
        int vertsPerEdge = topRoundSegments * 2; // 每段包含外圈和内圈顶点
        var newNormals = mesh.normals;

        for (int r = 0; r < radialSegments; r++)
        {
            // 获取顶层侧壁的外圈和内圈顶点（这些顶点已被拉坯更新）
            Vector3 topOuter = newVertices[topRingStart + r * 2];
            Vector3 topInner = newVertices[topRingStart + r * 2 + 1];

            float angle = (float)r / radialSegments * Mathf.PI * 2f;
            float cosAngle = Mathf.Cos(angle);
            float sinAngle = Mathf.Sin(angle);
            Vector3 radialDir = new Vector3(cosAngle, 0, sinAngle);

            // 计算当前的壁厚
            Vector2 outerXZ = new Vector2(topOuter.x, topOuter.z);
            Vector2 innerXZ = new Vector2(topInner.x, topInner.z);
            float currentOuterRadius = outerXZ.magnitude;
            float currentInnerRadius = innerXZ.magnitude;
            float edgeThickness = currentOuterRadius - currentInnerRadius;

            // 防止厚度异常
            if (edgeThickness < 0.002f || currentInnerRadius >= currentOuterRadius)
            {
                edgeThickness = Mathf.Max(thickness, 0.005f);
            }

            // 圆角半径（基于实际壁厚）
            float roundRadius = edgeThickness * topRoundness * 0.5f;
            roundRadius = Mathf.Min(roundRadius, edgeThickness * 0.8f);

            // 重新生成圆角顶点和法线（从第1段开始，第0段是侧壁顶点）
            for (int seg = 1; seg <= topRoundSegments; seg++)
            {
                float t = (float)seg / topRoundSegments;
                // 从 0° 到 90° 的圆弧（垂直向上弯曲）
                float arcAngle = t * Mathf.PI * 0.5f;

                // 随着角度增加，半径向内收缩，高度向上增加
                float inwardShrink = (1f - Mathf.Cos(arcAngle)) * roundRadius;
                float heightOffset = Mathf.Sin(arcAngle) * roundRadius;

                // 外圈圆角顶点（保持在外侧，逐渐向内向上弯曲）
                float outerSegmentRadius = currentOuterRadius - inwardShrink;
                Vector3 outerEdgeVertex = new Vector3(
                    cosAngle * outerSegmentRadius,
                    topOuter.y + heightOffset,
                    sinAngle * outerSegmentRadius
                );

                int outerVertIndex = topEdgeStart + r * vertsPerEdge + (seg - 1) * 2;
                newVertices[outerVertIndex] = outerEdgeVertex;

                // 外圈法线（径向外+向上的混合）
                float normalRadialWeight = Mathf.Cos(arcAngle);
                float normalUpWeight = Mathf.Sin(arcAngle);
                Vector3 outerNormal = (
                    radialDir * normalRadialWeight + Vector3.up * normalUpWeight
                ).normalized;
                newNormals[outerVertIndex] = outerNormal;

                // 内圈圆角顶点（保持在内侧，逐渐向内向上弯曲）
                float innerSegmentRadius = currentInnerRadius - inwardShrink;
                Vector3 innerEdgeVertex = new Vector3(
                    cosAngle * innerSegmentRadius,
                    topInner.y + heightOffset,
                    sinAngle * innerSegmentRadius
                );

                int innerVertIndex = outerVertIndex + 1;
                newVertices[innerVertIndex] = innerEdgeVertex;

                // 内圈法线（径向内+向上的混合）
                Vector3 innerNormal = (
                    -radialDir * normalRadialWeight + Vector3.up * normalUpWeight
                ).normalized;
                newNormals[innerVertIndex] = innerNormal;
            }
        }

        mesh.vertices = newVertices;
        mesh.normals = newNormals;
        vertices = newVertices;
        mesh.RecalculateBounds();
    }

    Vector3 CalculateMeshCenter(Vector3[] vertices)
    {
        Vector3 center = Vector3.zero;
        foreach (Vector3 vertex in vertices)
        {
            center += vertex;
        }
        center /= vertices.Length;
        return center;
    }
}
