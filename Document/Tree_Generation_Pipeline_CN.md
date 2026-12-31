# 参数化树木生成与冠层几何表征模型

> NeosEnviSim v1.9.7.7 · 模型文档 · 本文以当前版本代码为唯一基准
> 核心实现：`Components/GeometryTools/TreeGenerator.cs`、`LeafDistributor.cs`、`TreeGeometryProcessor.cs`

---

## 1 概述

本管线由三个阶段组成，将“树木形态参数”映射为可供微气候、辐射与计算流体力学模拟直接使用的几何与物理表征量：

1. **分枝骨架生成**：以递归几何规则生长出三维枝干骨架，并栅格化为圆柱网格；
2. **叶簇散布**：在枝干骨架所张成的凸包包络面上按面积加权随机散布叶簇，形成完整的叶-枝树木精细模型；
3. **尺度适配与冠层表征**：将树木缩放到目标株高与冠幅半径并落位到种植点，构建简化的封闭冠层包络，进而计算体积、投影面积、叶面积、叶面积指数（LAI）与叶面积密度（LAD）。

管线的设计目标是：**形态可控**（参数直接对应树高、冠幅、分枝密度与长度衰减）、**可复现**（随机过程由显式种子控制），以及**物理可衔接**（输出量直接支撑辐射模型中的 Beer-Lambert 透射、散射特征厚度与投影遮挡计算）。

---

## 2 递归分枝骨架生成

### 2.1 初始主干与递归规则

骨架从单一竖直主干开始：

$$L_0 = \overline{S\,S'}, \qquad S' = S + (0, 0, H)$$

其中 $S$ 为树干起点， $H$ 为树干高度。设最大递归深度为 $D$，每节点最大分枝数为 $B$，逐层分枝概率为 $DG_d$、长度倍率为 $LG_d$（ $d = 0,1,\dots,D-1$）。递归过程 `RecursiveBranch(d, L)` 表达为：

1. 若 $d \geq D$，终止；
2. 以概率 $DG_d$ 决定是否继续：若 $\xi > DG_d$（ $\xi \sim U(0,1)$），终止且该枝不记录；
3. 否则记录当前枝 $L$（深度 $d$），并由 $L$ 生成 $n_d$ 条子枝，对每条子枝递归调用 `RecursiveBranch(d+1, L_child)`。

由于概率判定发生在记录之前，只有“继续分枝”的枝段才被计入骨架，树的末梢由深度终止产生。 $DG_d$ 越大、 $D$ 越大，树冠越密实。若输入的 $DG$ 或 $LG$ 序列长度不足，按默认值补足（ $DG$ 缺省 0.5， $LG$ 缺省 1.0），并将 $DG_d$ 截断至 $[0,1]$、 $LG_d$ 下限截断为 0.01。

### 2.2 子枝的几何构造

设父枝起点、终点分别为 $P_s, P_e$，定义取向树根方向的参考向量

$$\mathbf{b} = P_s - P_e, \qquad \left\|\mathbf{b}\right\| = \ell_{\text{parent}}$$

构造过程如下（以深度 $d$ 的长度倍率 $\lambda_d = LG_d$ 为基准）：

1. **旋转圆**：过父枝终点 $P_e$、以 $\mathbf{b}$ 为法向的平面上，作圆心为 $P_e$、半径为
$$\rho_d = R\,\left\|\mathbf{b}\right\|\,\lambda_d$$
的圆。 $R$ 为分枝扩散系数，满足 $\tan\theta = R$；
2. **基点**：取圆上距树根参考点 $S$ 最近的点
$$P_{\text{base}} = \arg\min_{\mathbf{p}\in\text{Circle}} \left\|\mathbf{p} - S\right\|$$
该选择使子枝整体偏向远离树根的一侧，形成类似向地性/向光性约束的树冠外形；
3. **基准子枝**：由 $P_e$ 指向
$$P_{\text{child}} = P_{\text{base}} - \lambda_d\,\mathbf{b}$$
的线段；
4. **周向均匀分布**：子枝数量
$$n_d = \max\!\left(1,\; \mathrm{round}\!\left(B\cdot DG_d\right)\right)$$
第 $i$ 条子枝由基准子枝绕轴 $\mathbf{b}$（过 $P_e$）旋转 $2\pi i / n_d$ 得到（ $i = 0,\dots,n_d-1$），从而同一节点处各子枝在父枝轴线周围等角间隔分布。

### 2.3 子枝长度与分枝角

由构造可得子枝矢量的分解：

$$\overrightarrow{P_e P_{\text{child}}} = \underbrace{\left(P_{\text{base}} - P_e\right)}_{\perp\,\mathbf{b},\;\|\cdot\| = \rho_d} + \underbrace{\lambda_d\left(P_e - P_s\right)}_{\parallel\,\mathbf{b}}$$

因此子枝长度与分枝角（与父枝方向的夹角）分别为：

$$\ell_{\text{child}} = \lambda_d\left\|\mathbf{b}\right\|\sqrt{1 + R^2}, \qquad \theta = \arctan R$$

即同一父枝的所有子枝等长、与父枝成同一角度 $\theta$，其长度按 $LG_d$ 相对于父枝缩放。于是整个骨架的尺度由 $H$ 与逐层 $LG_d$ 决定，而树冠的开展程度由 $R$ 与逐层 $DG_d$ 决定，两类参数作用相对独立。

### 2.4 枝干半径与网格化

第 $d$ 层枝段（主干 $d=0$）的圆柱半径为：

$$r_d = \max\!\left(0.001,\; TR\cdot RD^{\,d}\right)$$

其中 $TR$ 为主干半径， $RD\in(0,1]$ 为半径衰减因子。每条枝段通过 `Mesh.CreateFromCurvePipe` 生成圆柱网格（周向剖分数 $PS$，平端盖），逐段附加并合并为单一树木枝干网格 `treeMesh`。所有枝段线同时保留为枝线集合，供后续叶簇散布阶段识别树冠骨架范围。

网格化采用确定性参数（ $PS \geq 3$），仅递归分枝阶段消耗随机数，因而给定种子时输出唯一可复现。

### 2.5 参数与几何意义

| 参数 | 符号 | 单位 | 默认值 | 几何意义 |
|:---|:---:|:---:|:---:|:---|
| 树干起点 | $S$ | m | (0,0,0) | 树干根部位置 |
| 树干高度 | $H$ | m | 3.0 | 主干长度，决定树木基本高度尺度 |
| 分枝扩散 | $R$ | — | 0.6 | 分枝角 $\theta = \arctan R$（约 31°）与子枝相对长度因子 $\sqrt{1+R^2}$ |
| 递归深度 | $D$ | — | 3 | 最大分枝层数，控制枝系层级复杂度 |
| 每节点最大分枝数 | $B$ | — | 5 | 节点分枝数的上限 |
| 分枝概率序列 | $DG_d$ | — | 缺省 0.5 | 第 $d$ 层继续分枝的概率；同时决定实际分枝数 $\mathrm{round}(B\cdot DG_d)$ |
| 长度倍率序列 | $LG_d$ | — | 缺省 1.0 | 第 $d$ 层子枝相对父枝的长度倍率 |
| 主干半径 | $TR$ | m | 0.1 | 主干圆柱半径 |
| 半径衰减 | $RD$ | — | 0.7 | 逐层半径衰减因子 |
| 管段剖分数 | $PS$ | — | 6 | 圆柱周向分段数（ $\geq 3$） |
| 随机种子 | $Sd$ | — | 0 | 控制分枝概率抽取； $Sd < 0$ 时随机生成 |

---

## 3 叶簇在冠层包络面上的散布

枝干骨架只定义了枝系，需要在其外围“叶冠”区域补充叶片几何。本阶段不采用逐叶或逐枝附着的方式，而是将用户提供的叶簇网格（可由一个或多个网格合并而成）散布到枝干骨架所张成的三维凸包表面上，以少量参数获得可控的树冠叶量分布。

### 3.1 主干识别与冠层骨架点集

遍历全部枝线，取各枝线中点 $Z$ 坐标最低者为树干：

$$\text{trunk} = \arg\min_i \frac{Z_{\text{start}}^{(i)} + Z_{\text{end}}^{(i)}}{2}$$

排除主干后，对其余每条枝线的起点 $\mathbf{p}_s$、终点 $\mathbf{p}_e$ 与中点 $\mathbf{p}_m = (\mathbf{p}_s + \mathbf{p}_e)/2$ 构成点集 $\mathcal{P}$，共 $3(N-1)$ 个点（ $N$ 为枝线总数）。这些点覆盖了树冠骨架的空间范围，作为凸包输入。

### 3.2 三维凸包构造（QuickHull 增量算法）

在点集 $\mathcal{P}$ 上以增量方式构建三维凸包：

1. **初始四面体**：取 $X$ 方向极值点 $\mathbf{p}_{\min X}$、 $\mathbf{p}_{\max X}$，寻找距该线段最远的点 $\mathbf{p}_2$，再寻找距平面 $(\mathbf{p}_{\min X}, \mathbf{p}_{\max X}, \mathbf{p}_2)$ 最远的点 $\mathbf{p}_3$，构成非退化初始四面体；
2. **内部参考点**：取四面体几何中心 $\mathbf{p}_{\text{int}}$，用于保证所有面法向朝外；
3. **面-点归属**：对非四面体顶点，按其所处面的外侧（正侧）将其加入该面的外侧点集 `Outside`；
4. **增量扩展**：维护待处理面队列。对含外侧点的面，取其外侧集中距离最远的点 $\mathbf{p}_f$；收集所有从 $\mathbf{p}_f$ 可见的面构成可见集 $\mathcal{V}$；可见集与不可见集之间的边界边构成地平线（horizon）；由 $\mathbf{p}_f$ 与各地平线边构造新面，以 $\mathbf{p}_{\text{int}}$ 检验法向朝外，并将原可见面的外侧点重新归属到新面。重复直至所有面的外侧集为空；
5. **输出**：将凸包面三角化，得到封闭凸包网格。

该算法即 QuickHull（Barber et al., 1996）的三维增量实现，期望复杂度 $O(n\log n)$，对树冠骨架点这类近似凸分布的点集通常只需一轮迭代即可收敛。

### 3.3 面积加权三角面采样

在凸包表面生成 $N_c$ 个散布点，采用面积加权的均匀采样（等效于 Grasshopper 的 Populate Geometry 策略）：

1. 计算各三角面的面积 $A_j$ 及累积面积数组 $A_{\text{cum}}$， $A_{\text{total}} = \sum_j A_j$；
2. 生成均匀随机数 $r \sim U(0, A_{\text{total}})$，在累积数组上定位选中的三角面（面被选中的概率为 $P_j = A_j / A_{\text{total}}$），使表面上单位面积的点密度期望均匀；
3. 在选中三角形 $(\mathbf{a}, \mathbf{b}, \mathbf{c})$ 内生成均匀随机重心坐标：取 $u, v \sim U(0,1)$，若 $u + v > 1$ 则取 $(u,v) \leftarrow (1-u, 1-v)$，令 $w = 1 - u - v$，采样点为
$$\mathbf{p} = u\,\mathbf{a} + v\,\mathbf{b} + w\,\mathbf{c}$$

采样过程由分布种子 $DS$ 独立控制，改变 $N_c$ 或 $DS$ 不影响骨架形态。

### 3.4 仿射定位与随机缩放

以叶簇网格包围盒中心 $\mathbf{c}_{\text{leaf}}$ 为源参考点，对每个散布目标点 $\mathbf{p}_t$ 构造刚体变换加缩放（等效于 Grasshopper 的 Orient 语义）：先将叶簇参考点平移至 $\mathbf{p}_t$，再施加绕参考点的各向同性缩放与三轴旋转：

$$\mathbf{T}_k = \mathbf{T}_{\text{translate}}(\mathbf{p}_t - \mathbf{c}_{\text{leaf}})\cdot \mathbf{R}_z(\theta_z)\cdot \mathbf{R}_y(\theta_y)\cdot \mathbf{R}_x(\theta_x)\cdot \mathbf{S}(\mathbf{c}_{\text{leaf}}, s_k)$$

缩放因子 $s_k$ 的取值方式：

- 若指定固定缩放因子（ $SF > 0$），则 $s_k = SF$；
- 若 $SF = -1$，则在缩放区间 $[SR_{\min}, SR_{\max}]$（默认 $[0.1, 3.0]$）内以自动种子 $SS$ 均匀随机抽取：
$$s_k = SR_{\min} + \xi_k\,(SR_{\max} - SR_{\min}), \qquad \xi_k \sim U(0,1)$$

旋转角按叶簇自身的随机朝向给定（均匀分布于 $[0, 2\pi]$ 及 $[0, \pi]$ 的主轴倾角），使叶簇在树冠表面不呈规则排列。变换后的叶簇网格合并（追加）到枝干网格中，形成包含叶片的完整树木模型。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 叶簇网格 | LM | — | — | 单个或多个叶簇网格，内部合并为一个统一网格 |
| 叶簇数量 | $N_c$ | — | 500 | 凸包表面散布的叶簇实例数 |
| 分布种子 | $DS$ | — | 0 | 控制凸包表面采样位置 |
| 缩放因子 | $SF$ | — | −1 | $>0$ 时固定缩放； $-1$ 时在缩放区间内随机 |
| 缩放区间 | $[SR_{\min}, SR_{\max}]$ | — | [0.1, 3.0] | $SF=-1$ 时的均匀随机缩放范围 |
| 缩放种子 | $SS$ | — | 0 | 控制随机缩放抽取 |

---

## 4 尺度适配与冠层几何表征

前两阶段生成的树木具有参数化的抽象尺寸。本阶段将其适配到设计株高与冠幅，并构建简化冠层包络，以便辐射与流体模块使用。

### 4.1 非均匀缩放与落位

设完整树木网格的原始包围盒尺寸为 $W_{\text{orig}} \times D_{\text{orig}} \times H_{\text{orig}}$，目标树高为 $H_t$、目标冠幅半径为 $R_c$，则非均匀缩放矩阵为

$$\mathbf{T}_{\text{scale}} = \mathbf{S}\!\left(\mathbf{c}_{\text{bbox}},\; \frac{2R_c}{W_{\text{orig}}},\; \frac{2R_c}{D_{\text{orig}}},\; \frac{H_t}{H_{\text{orig}}}\right)$$

即水平两向按目标冠幅直径归一化、竖向按目标树高归一化。随后平移使树木底面中心对齐至种植点 $\mathbf{P}$：

$$\mathbf{T}_{\text{move}} = \mathbf{T}_{\text{translate}}(\mathbf{P} - \mathbf{b}_{\text{center}})$$

非均匀缩放会改变叶簇形态的纵横比，但在建筑与城市尺度模拟中，树高与冠幅是设计中真正可控的量，该处理使外部几何与设计参数严格一致。

### 4.2 简化冠层包络

完整树木网格包含大量叶片面片，无法直接用于体积、投影与透射长度的计算。因此基于缩放后的完整模型生成封闭的简化冠层包络：

- **ShrinkWrap（默认）**：调用 `Mesh.ShrinkWrap` 将复杂几何收缩包裹为近似闭合包络网格，目标边长 $L$（Edge Length，默认 1.0 m）控制包络分辨率；
- **凸包回退**：若 ShrinkWrap 不可用或失败，收集全部网格顶点，以三维凸包（与第 3.2 节同一算法族）生成包络网格。

简化冠层网格具有封闭、单层、低面数的性质，后续体积与投影计算均在它之上进行。

### 4.3 体积与投影面积

- **冠层体积**：由封闭包络网格的质量属性计算
$$V_{\text{crown}} = \text{Volume}(\text{Canopy})$$
- **投影面积**：为避免精细叶片网格相互重叠导致面积高估，投影同样基于简化冠层：
  1. 将包络网格全部顶点的 $Z$ 坐标置零，投影到 XY 平面；
  2. 提取平面投影后的轮廓线；
  3. 由闭合轮廓构造平面 Brep（自动处理外环与内环）；
  4. 计算平面区域面积
$$A_{\text{proj}} = \text{Area}(\text{Brep}_{\text{proj}})$$

投影轮廓所围成的平面区域同时作为二维投影网格输出，可直接作为辐射模型的水平投影遮挡体，或用于 CFD 的植被阻力源项布置预处理的几何基础。

### 4.4 叶面积、叶面积指数与叶面积密度

- **总叶面积**：对缩放后的完整树木网格（含枝干与叶簇）全部面片面积求和：
$$LA = \sum_{i} \text{Area}(\text{mesh}_i)$$
- **叶面积指数**：单位地面投影面积上的叶面积
$$LAI = \frac{LA}{A_{\text{proj}}}$$
- **叶面积密度**：单位冠层体积内的叶面积
$$LAD = \frac{LA}{V_{\text{crown}}}$$

当分母非正（包络退化）时，相应比值取 0，避免数值异常。以默认参数为例， $N_c=500$ 的叶簇在冠层包络上分布，使得 $LA$ 与 $N_c$ 近似成线性关系，而 $LAI$ 与 $LAD$ 随 $N_c$ 单调增加，可用于按目标 LAI 反推所需叶簇数。

### 4.5 与辐射/热环境模型的衔接

本管线输出的特征量在后续物理模型中的用途如下：

| 特征量 | 用途 |
|:---|:---|
| 精细树木网格（Tree Detail） | 辐射模型中参与分解视角因子的树木遮挡判定（ $F_{\text{TVF}}$）与直射 Beer-Lambert 透射的命中判定 |
| 简化冠层网格（Tree Canopy） | 提供直射透射的穿行路径长度 $s$ 与散射特征冠层厚度 $l$（所有冠层网格联合包围盒的竖向尺度） |
| $LAD$ | 与消光系数 $k_c$ 共同决定冠层透射率 $\tau = \exp(-k_c\cdot LAD\cdot s)$ |
| 投影网格 / 投影面积 | 水平投影遮挡、遮阳覆盖分析以及 CFD 植被阻力区几何 |

其中 $LAD$ 与 $k_c$ 的组合体现了 Beer-Lambert 定律的物理含义：光学厚度等于单位体积叶面积（ $LAD$）与穿行距离（ $s$）之积乘以消光系数（ $k_c$，默认 0.5）。因此本阶段对 $V_{\text{crown}}$ 与 $LA$ 的估计精度直接决定了下游辐射计算的植被衰减量。

---

## 5 程序实现

### 5.1 管线流程

```
分枝骨架生成（S, H, R, D, B, DG, LG, TR, RD, PS, Sd）
    ├── 枝干网格 TM、枝线 BL
    └── 叶簇散布（LM, TM, BL, N_c, DS, SF, SR, SS）
            └── 完整树木模型（含叶）
                    └── 尺度适配与冠层表征（TM, P, H_t, R_c, L, ShrinkWrap）
                            ├── 精细树木模型（Tree Detail）
                            ├── 简化冠层（Tree Canopy）→ V_crown
                            ├── 投影网格 → A_proj
                            └── LA → LAI = LA/A_proj，LAD = LA/V_crown
```

三个阶段的几何数据沿管线单向流动，无回馈，因而任一阶段的参数变化只影响其下游结果。随机性全部来自显式种子（骨架、散布位置、散布缩放），保证同参数重复计算的结果一致。

### 5.2 数值稳健性

- 骨架生成对物理参数作前置校验： $H>0$、 $D\geq 0$、 $B\geq 1$、 $TR>0$、 $RD\in(0,1]$、 $PS\geq 3$，不满足时报告运行时错误并中止；
- 参数序列长度不足时自动补齐（ $DG$ 以 0.5、 $LG$ 以 1.0 补齐），逐项截断到有效范围；
- 半径截断下限 0.001 m、长度倍率下限 0.01，避免管状网格退化；
- 缩放阶段 $LAI$、 $LAD$ 在分母非正时取 0；
- 叶簇网格为可选输入：未提供叶簇时仅输出枝干模型，仍可继续管道后续计算。

### 5.3 坐标与单位约定

坐标系为右手系（X 东、Y 北、Z 上），长度单位为 m，角度在内部以弧度计算；所有随机过程使用系统随机数生成器并受种子控制，跨平台不保证跨版本数值一致，但同一次运行内可复现。

---

## 6 参数汇总

### 6.1 骨架生成参数

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Trunk Start | $S$ | m | (0,0,0) | 树干起点/树根 |
| Trunk Height | $H$ | m | 3.0 | 主干高度 |
| Branch Spread | $R$ | — | 0.6 | 分枝角正切与子枝长度因子 |
| Recursion Depth | $D$ | — | 3 | 最大递归深度 |
| Max Branches | $B$ | — | 5 | 每节点最大子枝数 |
| Division Graph | $DG_d$ | — | 0.5（逐层） | 逐层分枝概率 |
| Length Graph | $LG_d$ | — | 1.0（逐层） | 逐层长度倍率 |
| Trunk Radius | $TR$ | m | 0.1 | 主干半径 |
| Radius Decay | $RD$ | — | 0.7 | 半径逐层衰减因子 |
| Pipe Segments | $PS$ | — | 6 | 圆柱剖分数 |
| Seed | $Sd$ | — | 0 | 随机种子 |

### 6.2 叶簇散布参数

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Cluster Count | $N_c$ | — | 500 | 叶簇实例数 |
| Distribution Seed | $DS$ | — | 0 | 散布位置随机种子 |
| Scale Factor | $SF$ | — | −1 | 固定缩放；−1 表示随机缩放 |
| Scale Range | $[SR_{\min}, SR_{\max}]$ | — | [0.1, 3.0] | 随机缩放区间 |
| Scale Seed | $SS$ | — | 0 | 随机缩放种子 |

### 6.3 尺度适配与表征参数

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Plant Point | $\mathbf{P}$ | m | (0,0,0) | 种植点 |
| Height | $H_t$ | m | 7.0 | 目标树高 |
| Crown Radius | $R_c$ | m | 3.0 | 目标冠幅半径 |
| Edge Length | $L$ | m | 1.0 | ShrinkWrap 目标边长，控制简化冠层分辨率 |
| ShrinkWrap | — | — | true | true 用 ShrinkWrap，false 用凸包生成简化冠层 |

---

## 7 参考文献

1. **Barber, C. B., Dobkin, D. P., & Huhdanpaa, H.** (1996). The Quickhull algorithm for convex hulls. *ACM Transactions on Mathematical Software*, 22(4), 469–483.
2. **Campbell, G. S., & Norman, J. M.** (1998). *An Introduction to Environmental Biophysics* (2nd ed.). Springer.
3. **de Reffye, P., Edelin, C., Françon, J., Jaeger, M., & Puech, C.** (1988). Plant models faithful to botanical structure and development. *ACM SIGGRAPH Computer Graphics*, 22(4), 151–158.
4. **Monteith, J. L., & Unsworth, M. H.** (2013). *Principles of Environmental Physics: Plants, Animals, and the Atmosphere* (4th ed.). Academic Press.
5. **Prusinkiewicz, P., & Lindenmayer, A.** (1990). *The Algorithmic Beauty of Plants*. Springer-Verlag.
6. **Ross, J.** (1981). *The Radiation Regime and Architecture of Plant Stands*. Dr. W. Junk Publishers.
7. **Weber, J., & Penn, J.** (1995). Creation and rendering of realistic trees. *Proceedings of SIGGRAPH '95*, 119–128.
