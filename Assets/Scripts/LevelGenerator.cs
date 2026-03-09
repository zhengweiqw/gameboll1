using UnityEngine;
using System.Collections.Generic;

public class LevelGenerator : MonoBehaviour
{
    [Header("平台设置")]
    public GameObject platformPrefab;
    public float spacing = 2f;

    [Header("玩家引用")]
    [Tooltip("不填则自动查找 PlayerJump")]
    public Transform player;

    public const int ROWS = 4;
    public const int COLS = 5;
    public const int CENTER = 2;

    // grid[row, col]: 0=空, 1=平台
    // row 0 = 底部(玩家所在层), row 3 = 顶部
    private readonly int[,] grid = new int[ROWS, COLS];
    private readonly GameObject[,] visuals = new GameObject[ROWS, COLS];

    // 主路径在最顶行的列号，用于向上扩展时继续路径
    private int pathCol = CENTER;

    // row=0 对应的世界行号，用于计算平台 Y 坐标
    private int baseRow = 0;

    private PlayerJump playerJump;
    private readonly Queue<GameObject> pool = new Queue<GameObject>();

    public int columns => COLS;
    public float GridCenterX => CENTER * spacing;

    public bool HasPlatformAt(int row, int col)
    {
        if (row < 0 || row >= ROWS || col < 0 || col >= COLS) return false;
        return grid[row, col] == 1;
    }

    public GameObject GetVisualAt(int row, int col)
    {
        if (row < 0 || row >= ROWS || col < 0 || col >= COLS) return null;
        return visuals[row, col];
    }

    public float GetRowWorldY(int row)
    {
        return (baseRow + row) * spacing;
    }

    // ─────────────────── 生命周期 ───────────────────

    private void Start()
    {
        if (player == null)
        {
            var pj = FindAnyObjectByType<PlayerJump>();
            if (pj != null) player = pj.transform;
        }

        if (player != null)
        {
            playerJump = player.GetComponent<PlayerJump>();
            if (playerJump != null)
                playerJump.OnJumped += OnPlayerJumped;
        }

        GeneratePlatforms();
        SyncVisuals();

        if (player != null)
        {
            float x = CENTER * spacing;
            float y = baseRow * spacing;

            GameObject platObj = visuals[0, CENTER];
            if (platObj != null)
            {
                Collider platCol = platObj.GetComponent<Collider>();
                if (platCol != null)
                    y = platCol.bounds.max.y;
                else
                    y += 0.5f;
            }

            Collider ballCol = player.GetComponent<Collider>();
            float ballHalfH = ballCol != null ? ballCol.bounds.extents.y : 0.5f;
            player.position = new Vector3(x, y + ballHalfH, 0f);
        }
    }

    private void OnDestroy()
    {
        if (playerJump != null)
            playerJump.OnJumped -= OnPlayerJumped;
    }

    // ─────────────────── 核心：初始平台生成 ───────────────────

    /// <summary>
    /// 生成 4×5 初始平台网格。
    /// 从 row=0 col=2 开始，沿主路径逐层向上生成。
    /// 每层 80% 生成 1 个平台，20% 生成 2 个平台。
    /// 约束：平台正上方不可再放平台，col 范围 [0,4]。
    /// </summary>
    public void GeneratePlatforms()
    {
        for (int r = 0; r < ROWS; r++)
            for (int c = 0; c < COLS; c++)
                grid[r, c] = 0;

        grid[0, CENTER] = 1;
        pathCol = CENTER;

        for (int row = 0; row < ROWS - 1; row++)
            pathCol = GenerateNextRow(row, pathCol);
    }

    /// <summary>
    /// 基于 currentRow 的 pathCol，在 currentRow+1 层生成平台，
    /// 返回主路径在新层的列号。
    /// </summary>
    private int GenerateNextRow(int currentRow, int currentPathCol)
    {
        int left  = currentPathCol - 1;
        int right = currentPathCol + 1;

        bool canLeft  = left >= 0    && grid[currentRow, left]  == 0;
        bool canRight = right < COLS && grid[currentRow, right] == 0;

        if (!canLeft && !canRight) return currentPathCol;

        int dir;
        if (canLeft && canRight)
            dir = Random.value < 0.5f ? -1 : 1;
        else
            dir = canLeft ? -1 : 1;

        int mainCol = currentPathCol + dir;
        grid[currentRow + 1, mainCol] = 1;

        if (canLeft && canRight && Random.value < 0.2f)
            grid[currentRow + 1, currentPathCol - dir] = 1;

        return mainCol;
    }

    // ─────────────────── 核心：水平滚动 ───────────────────

    private void OnPlayerJumped(int direction)
    {
        if (direction < 0)
            ShiftRight();
        else
            ShiftLeft();
        ScrollUp();
    }

    /// <summary>
    /// 玩家向右上跳 → 地图整体左移一列。
    /// 删除最左列(col=0)，最右侧(col=4)生成新列。
    /// </summary>
    public void ShiftLeft()
    {
        for (int r = 0; r < ROWS; r++)
        {
            ReturnVisual(r, 0);
            for (int c = 0; c < COLS - 1; c++)
            {
                grid[r, c] = grid[r, c + 1];
                MoveVisual(r, c + 1, c);
            }
            grid[r, COLS - 1] = 0;
            visuals[r, COLS - 1] = null;
        }

        FillNewColumn(COLS - 1);
        SyncVisuals();
    }

    /// <summary>
    /// 玩家向左上跳 → 地图整体右移一列。
    /// 删除最右列(col=4)，最左侧(col=0)生成新列。
    /// </summary>
    public void ShiftRight()
    {
        for (int r = 0; r < ROWS; r++)
        {
            ReturnVisual(r, COLS - 1);
            for (int c = COLS - 1; c > 0; c--)
            {
                grid[r, c] = grid[r, c - 1];
                MoveVisual(r, c - 1, c);
            }
            grid[r, 0] = 0;
            visuals[r, 0] = null;
        }

        FillNewColumn(0);
        SyncVisuals();
    }

    /// <summary>
    /// 为新出现的边缘列随机填充平台。
    /// 约束：同列相邻行不能同时有平台。
    /// </summary>
    private void FillNewColumn(int col)
    {
        for (int r = 0; r < ROWS; r++)
        {
            if (r > 0 && grid[r - 1, col] == 1)
            {
                grid[r, col] = 0;
                continue;
            }
            grid[r, col] = Random.value < 0.3f ? 1 : 0;
        }
    }

    // ─────────────────── 垂直滚动 ───────────────────

    /// <summary>
    /// 玩家向上跳一层后调用：底行移除，整体下移，顶部按路径算法生成新行。
    /// </summary>
    public void ScrollUp()
    {
        for (int c = 0; c < COLS; c++)
            ReturnVisual(0, c);

        for (int r = 0; r < ROWS - 1; r++)
            for (int c = 0; c < COLS; c++)
            {
                grid[r, c] = grid[r + 1, c];
                MoveVisual(r + 1, c, r, c);
            }

        for (int c = 0; c < COLS; c++)
        {
            grid[ROWS - 1, c] = 0;
            visuals[ROWS - 1, c] = null;
        }

        pathCol = GenerateNextRow(ROWS - 2, pathCol);
        baseRow++;
        SyncVisuals();
    }

    // ─────────────────── 视觉同步 & 对象池 ───────────────────

    private void SyncVisuals()
    {
        for (int r = 0; r < ROWS; r++)
        {
            for (int c = 0; c < COLS; c++)
            {
                if (grid[r, c] == 1)
                {
                    if (visuals[r, c] == null)
                        visuals[r, c] = GetFromPool();

                    var obj = visuals[r, c];
                    obj.transform.position = new Vector3(
                        c * spacing,
                        (baseRow + r) * spacing,
                        0f
                    );
                    obj.SetActive(true);
                }
                else if (visuals[r, c] != null)
                {
                    ReturnToPool(visuals[r, c]);
                    visuals[r, c] = null;
                }
            }
        }
    }

    private void MoveVisual(int fromR, int fromC, int toC)
    {
        visuals[fromR, toC] = visuals[fromR, fromC];
        visuals[fromR, fromC] = null;
    }

    private void MoveVisual(int fromR, int fromC, int toR, int toC)
    {
        visuals[toR, toC] = visuals[fromR, fromC];
        visuals[fromR, fromC] = null;
    }

    private void ReturnVisual(int r, int c)
    {
        if (visuals[r, c] != null)
        {
            ReturnToPool(visuals[r, c]);
            visuals[r, c] = null;
        }
    }

    private GameObject GetFromPool()
    {
        return pool.Count > 0 ? pool.Dequeue() : Instantiate(platformPrefab);
    }

    private void ReturnToPool(GameObject obj)
    {
        obj.SetActive(false);
        pool.Enqueue(obj);
    }
}
