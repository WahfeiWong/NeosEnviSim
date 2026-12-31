# 行人动力学模拟模块（NeosExplorer）

> NeosEnviSim v1.9.7.7 · 模型文档 · 本文以当前版本代码为唯一基准
> 核心实现：`Components/Explorer/PedestrianSimulator.cs`、`ExplorerSimulator.cs`、`HybridSimulator.cs` 及配置与可视化组件

---

## 1 概述

本模块是面向建筑与城市公共空间的行人微观仿真引擎，采用基于个体的建模（agent-based modelling）范式，在二维平面内以离散时间步推进大量异质行人（代理）的受力与运动。每个代理具有质量、身体半径、期望速度、最大速度、排斥强度与视野范围等属性，其运动由**社会力模型**（Social Force Model, SFM）控制，并由上层导航行为决定期望速度方向。

模块面向三类行为模式，对应三种模拟机制：

| 行为模式 | 导航机制 | 主要文献依据 |
|:---|:---|:---|
| 路径跟随（Path Following） | 全局静态路径（可视图 + A\*）逐点跟随 | Helbing & Molnár (1995); Lozano-Pérez & Wesley (1979); Hart et al. (1968) |
| 自主探索（Exploring） | 视野锥引导点 + 惯性机制的局部实时导航 | 本模块方法 |
| 混合模式（Hybrid） | 按比例随机分配上述两种机制 | — |

三种模式的底层动力学（社会力、障碍物排斥、阻尼、积分更新）完全相同，差异仅在于期望速度方向 $\mathbf{e}_i$ 的生成方式。模块的数据层由若干轻量配置对象组成：代理生成器定义个体属性，目的地与兴趣点定义目标序列与停留行为，障碍物定义几何边界与排斥参数，仿真设置定义时间步长、调度与全局阈值。

---

## 2 社会力动力学

### 2.1 运动方程

每个代理 $i$ 的速度与位置满足牛顿第二定律：

$$m_i \frac{d\mathbf{v}_i}{dt} = \mathbf{f}_i^{\text{drive}} + \mathbf{f}_i^{\text{obs}} + \mathbf{f}_i^{\text{soc}} + \mathbf{f}_i^{\text{damp}}$$

采用显式欧拉积分（半隐式更新：先更新速度，再以新速度推进位置）：

$$\mathbf{v}_i(t+\Delta t) = \mathrm{clip}_{v_i^{\max}}\!\left(\mathbf{v}_i(t) + \frac{\mathbf{F}_i}{m_i}\Delta t\right)$$

$$\mathbf{x}_i(t+\Delta t) = \mathbf{x}_i(t) + \mathbf{v}_i(t+\Delta t)\,\Delta t$$

其中 $\mathrm{clip}_{v^{\max}}$ 表示速度幅值不超过 $v_i^{\max}$ 的径向截断。运动方向 $\mathbf{d}_i^{\text{move}}$ 由实际位移归一化得到；若本步无位移但速度非零，则取速度方向。

| 符号 | 含义 | 单位 |
|:---:|:---|:---:|
| $m_i$ | 代理质量 | kg |
| $\mathbf{v}_i$ | 当前速度向量 | m/s |
| $\mathbf{x}_i$ | 当前位置向量 | m |
| $\mathbf{F}_i$ | 作用于代理的合力 | N |
| $\Delta t$ | 仿真时间步长 | s |

### 2.2 驱动力

驱动力使代理速度趋向期望速度 $\mathbf{v}_i^{\text{des}}$，其特征时间由松弛时间 $\tau_i$ 控制：

$$\mathbf{f}_i^{\text{drive}} = \frac{m_i}{\tau_i}\left(\mathbf{v}_i^{\text{des}} - \mathbf{v}_i\right) p_i$$

$$\mathbf{v}_i^{\text{des}} = \mathbf{e}_i \, v_i^{\text{des}} \, p_i$$

其中 $p_i$ 为强度因子（见第 6.2 节），期望速度方向 $\mathbf{e}_i$ 取决于导航状态：正常导航时指向当前目标点 $\mathbf{x}_{\text{target}}$（当前路径点、兴趣点或目的地）：

$$\mathbf{e}_i = \frac{\mathbf{x}_{\text{target}} - \mathbf{x}_i}{\left\|\mathbf{x}_{\text{target}} - \mathbf{x}_i\right\|}$$

惯性状态下取实际运动方向 $\mathbf{e}_i = \mathbf{d}_i^{\text{move}}$；探索模式中惯性且存在引导点时，期望速度由惯性方向与引导点方向加权合成（见第 4.2 节）。注意 $p_i$ 同时作用于期望速度与驱动力增益，因此强度因子通过 $p_i^2$ 影响有效驱动刚度。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 期望速度 | $v_i^{\text{des}}$ | m/s | 1.3 | 无约束步行速度，典型 [0.5, 2.0] |
| 最大速度 | $v_i^{\max}$ | m/s | 2.5 | 速度上限，奔跑时可至 5 |
| 松弛时间 | $\tau_i$ | s | 0.5 | 加速/减速响应时间常数 |
| 强度因子 | $p_i$ | — | 1.0 | 当前路段（兴趣点或目的地）的吸引力缩放 |

### 2.3 障碍物排斥力

障碍物边界对代理施加短程指数排斥力：

$$\mathbf{f}_i^{\text{obs}} = \sum_j A_j \exp\!\left(-\frac{d_{ij}^{\text{eff}}}{B_j}\right)\mathbf{n}_{ij}$$

$$d_{ij}^{\text{eff}} = \max\!\left(d_{ij} - r_i,\; 0.001\right)$$

其中 $d_{ij}$ 为代理中心到障碍物曲线最近点的距离，$r_i$ 为身体半径，$\mathbf{n}_{ij}$ 为由最近点指向代理中心的单位向量。当代理与障碍物重叠（$d_{ij} \leq r_i$）时有效距离取 0.001 m，斥力达到 $A_j e^{-0.001/B_j} \approx A_j$ 的量级，阻止进一步侵入。障碍物曲线需为逆时针绘制的闭合多段线，以保证法向与内部定义一致。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 障碍物排斥强度 | $A_j$ | N | 500 | 接触面附近的排斥力幅值 |
| 障碍物作用距离 | $B_j$ | m | 0.2 | 衰减特征长度，控制“感知边界”厚度 |
| 身体半径 | $r_i$ | m | 0.3 | 代理等效圆柱半径 |

### 2.4 行人交互力

代理之间的相互作用采用分段指数形式，按身体重叠与距离分为三档，检测范围为 $10\,\tilde{d}_{ij}$（其中 $\tilde{d}_{ij} = r_i + r_j$ 为两代理半径之和），超出该范围的弱排斥可忽略：

**① 身体重叠（$d_{ij} < \tilde{d}_{ij}$，$d_{\text{eff}} < 0$）** — 弹性压缩式强排斥：

$$\mathbf{f}_{ij}^{\text{strong}} = \frac{A_i + A_j}{2}\exp\!\left(\frac{-d_{\text{eff}}}{l_o}\right)\mathbf{n}_{ij}, \qquad l_o = 0.1\ \text{m}$$

其中 $d_{\text{eff}} = d_{ij} - \tilde{d}_{ij}$，重叠量 $-d_{\text{eff}} = \tilde{d}_{ij} - d_{ij}$。特征长度 $l_o = 0.1$ m 表征身体弹性压缩时的短程恢复尺度。

**② 近距离（$\tilde{d}_{ij} \leq d_{ij} < 2\tilde{d}_{ij}$）** — 中等排斥：

$$\mathbf{f}_{ij}^{\text{med}} = \frac{A_i + A_j}{2}\exp\!\left(-\frac{d_{ij}}{\tilde{d}_{ij}}\right)\mathbf{n}_{ij}$$

**③ 社交距离（$2\tilde{d}_{ij} \leq d_{ij} < 10\tilde{d}_{ij}$）** — 弱排斥：

$$\mathbf{f}_{ij}^{\text{weak}} = A_i \exp\!\left(-\frac{d_{ij}}{2\tilde{d}_{ij}}\right)\mathbf{n}_{ij}$$

方向 $\mathbf{n}_{ij}$ 由代理 $j$ 指向代理 $i$。三档函数在分界处连续但导数不连续（$d_{ij}=\tilde{d}_{ij}$ 时第②档与第③档分别给出 $\frac{A_i+A_j}{2}e^{-1}$ 与 $A_i e^{-0.5}$），属分段经验构造。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 代理排斥强度 | $A_i$ | N | 3.0 | 个体社会排斥幅值 |
| 行人间距 | $d_{ij}$ | m | — | 两代理中心欧氏距离 |
| 半径之和 | $\tilde{d}_{ij}$ | m | 0.6 | $r_i + r_j$ |
| 重叠特征长度 | $l_o$ | m | 0.1 | 身体重叠时的排斥衰减尺度 |

### 2.5 阻尼力与速度限制

阻尼力模拟环境摩擦与能量耗散，使无驱动时速度指数衰减：

$$\mathbf{f}_i^{\text{damp}} = -\mu\,\mathbf{v}_i$$

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 阻尼系数 | $\mu$ | kg/s | 0.5 | 速度耗散系数 |

速度更新后施加最大速度约束：

$$\left\|\mathbf{v}_i(t+\Delta t)\right\| = \min\!\left(\left\|\mathbf{v}_i(t+\Delta t)\right\|,\; v_i^{\max}\right)$$

### 2.6 时间离散与步进

仿真以离散时间步推进，每个时间步对应实际时间 $\Delta t$（Time Per Step），每次解算执行固定数量的时间步（Steps Per Iteration）。在所有外力均在同一时刻评估（显式格式）的前提下，步长应满足稳定条件：$\Delta t$ 远小于 $\tau_i$ 与阻尼时间 $m_i/\mu$ 的最小值。默认 $\Delta t = 0.1$ s、$\tau_i = 0.5$ s，满足 $\Delta t < \tau_i$。

---

## 3 全局路径规划（可视图 + A\*）

路径跟随模式为每个代理（或每个生成点）离线计算一条从起点经兴趣点到终点的全局最短路径，导航时逐点跟随。

### 3.1 障碍物偏置与可见图

1. **导航偏置**：对每个障碍物曲线向外偏移 $\delta_{\text{nav}}$，生成安全边界；偏移失败时回退到原始曲线；
2. **顶点集合**：收集起点、兴趣点、终点，以及各偏移曲线的顶点（对偏移曲线离散化后取顶点）；
3. **可见边构建**：对所有顶点对 $(u,v)$ 检验线段是否与任一偏移曲线发生**内部相交**，可见者以欧氏距离为权重加入图（无向边）；
4. **A\* 搜索**：以欧氏距离为启发式

$$h(\mathbf{x}) = \left\|\mathbf{x} - \mathbf{x}_{\text{goal}}\right\|$$

在图上搜索最短路径，得到顶点序列并转为折线。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 导航偏移 | $\delta_{\text{nav}}$ | m | 0.5 | 障碍物安全边界外扩距离 |

### 3.2 可见性判定

连线有效性由双重检验确认：

- **曲线相交检验**：以 Rhino `Intersection.CurveCurve` 计算线段与偏移曲线的交点，仅当存在内部交点（非端点相交）时判定为不可见；端点相交（路径在拐角处接触障碍物顶点）予以忽略，并以 0.1 的容差比较顶点；
- **内部点检验**：在连线的 $1/4,\,1/2,\,3/4$ 处取采样点，若任一样本点位于任一障碍物偏移曲线内部，则判定不可见。

### 3.3 目标序列与访问次序

当存在多个兴趣点时，路径按目标序列逐段求解并拼接（段间重复点去除）。目标序列的生成取决于兴趣点访问模式：

**自动模式（默认）**：兴趣点按与起点的直线距离升序排列：

$$\mathcal{W} = \left[\mathbf{x}_{\text{start}},\; \operatorname{sort}\left(\mathcal{P}_{\text{POI}},\; \|\cdot - \mathbf{x}_{\text{start}}\|\right),\; \mathbf{x}_{\text{end}}\right]$$

**索引顺序模式**：兴趣点严格按输入列表索引顺序访问：

$$\mathcal{W} = \left[\mathbf{x}_{\text{start}},\; \mathbf{x}_{\text{POI}}^{(0)},\; \mathbf{x}_{\text{POI}}^{(1)},\; \dots,\; \mathbf{x}_{\text{end}}\right]$$

索引顺序模式还支持返程次序控制：返程代理若保持顺序，则兴趣点按正序访问；否则按逆序访问（先最后访问的兴趣点）。

### 3.4 路径跟随

代理初始位于路径第 0 点，当前索引从第 1 点开始。每个时间步检查代理到当前路径点的距离：若小于引导阈值 $\delta_{\text{guide}}$，则索引推进至下一个路径点，同时激活惯性计数器 $T_{\text{inertia}}$（步）。在惯性期间，期望速度方向取实际运动方向（不指向路径点），使行人在拐角处保持平滑过渡而非瞬时转向；惯性计数器递减至零后恢复指向新路径点。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 引导阈值 | $\delta_{\text{guide}}$ | m | 1.0 | 判定到达路径点的距离阈值 |
| 惯性时长 | $T_{\text{inertia}}$ | steps | 15 | 到达路径点后维持原方向的步数 |

---

## 4 自主探索行为模型

探索模式不依赖预计算路径，代理依据局部视野与惯性实时决定方向，模拟无明确路线、以漫游为主的行人行为。

### 4.1 引导点检测

当代理至当前目标（兴趣点或目的地）的直线路径被障碍物阻挡，或代理处于卡住状态时，在视野锥内搜索最近的障碍物偏置曲线顶点作为引导点 $\mathbf{x}_{\text{guide}}$。候选顶点须满足：

$$\arccos\!\left(\mathbf{d}_i^{\text{move}} \cdot \frac{\mathbf{x}_v - \mathbf{x}_i}{\|\mathbf{x}_v - \mathbf{x}_i\|}\right) \leq \frac{\alpha_i}{2}$$

$$0.5\,r_i \leq \left\|\mathbf{x}_v - \mathbf{x}_i\right\| \leq D_i^{\text{view}}$$

即顶点位于运动方向前方、视野半角 $\alpha_i/2$ 与视野距离 $D_i^{\text{view}}$ 之内，且不近于 $0.5 r_i$（避免引导点落在代理自身位置附近）。满足条件者取距离最近者。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 视野角度 | $\alpha_i$ | rad | $\pi$ | 视野圆锥全角（默认 180°） |
| 视野距离 | $D_i^{\text{view}}$ | m | 20.0 | 最远可视距离 |
| 引导阈值 | $\delta_{\text{guide}}$ | m | 1.0 | 到达引导点后触发惯性的距离阈值 |

### 4.2 惯性机制与速度合成

当代理与引导点距离小于 $\delta_{\text{guide}}$ 时，引导点解除并激活惯性（计数器置为 $T_{\text{inertia}}$）。惯性期间，期望速度为惯性方向与引导点方向的加权合成：

$$\mathbf{v}^{\text{des}} = 0.6\,\mathbf{v}^{\text{inertia}} + 0.4\,\mathbf{v}^{\text{guide}}$$

$$\mathbf{v}^{\text{inertia}} = \mathbf{d}_i^{\text{move}}\,v_i^{\text{des}}\,p_i, \qquad \mathbf{v}^{\text{guide}} = \frac{\mathbf{x}_{\text{guide}} - \mathbf{x}_i}{\|\mathbf{x}_{\text{guide}} - \mathbf{x}_i\|}\,v_i^{\text{des}}\,p_i$$

权重 0.6/0.4 体现了“惯性优先、引导修正”的局部导航策略，避免代理在相邻引导点之间来回振荡。惯性计数器剩余步数不大于 5 时，引导点被提前卸载，仅保留惯性项，以便平稳结束绕障动作；计数器归零后清除惯性状态，恢复指向目标的直接导航。

### 4.3 障碍物碰撞检测

探索模式下的绕障触发条件为：代理当前位置到当前目标的线段与任一障碍物偏置曲线（偏移量取 $r_i$）存在内部相交，即

$$\text{blocked} = \mathrm{InternalIntersection}\!\left(\overline{\mathbf{x}_i \mathbf{x}_{\text{target}}},\; \mathrm{Offset}(\text{Obstacle}, r_i)\right) \neq \varnothing$$

检测到阻挡时执行引导点搜索并转向引导点；若路径畅通则不使用引导点，直接朝目标运动。与路径跟随模式不同，探索模式的“偏置”在碰撞检测中使用代理半径 $r_i$，在引导点候选搜索中使用导航偏移 $\delta_{\text{nav}}$。

### 4.4 卡住检测与恢复

**检测条件**：代理在 $T_{\text{stay}} + 10$ 个时间步内的位移小于阈值 $\epsilon_{\text{stuck}}$：

$$\left\|\mathbf{x}_i(t) - \mathbf{x}_i(t - T_{\text{stay}} - 10)\right\| < \epsilon_{\text{stuck}}$$

路径跟随模式取 $\epsilon_{\text{stuck}} = 0.1$ m；探索模式取 $\epsilon_{\text{stuck}} = 0.5\,r_i$。

**恢复策略**：

- **探索模式**：标记为卡住后重新进行引导点搜索，直至检测到足够位移后自动解除；
- **路径跟随模式**：在视野内检索最近的可见路径点作为恢复目标 $\mathbf{x}_{\text{rec}}$，以目的地强度驱动代理向恢复点移动；一旦到达恢复点即恢复正常路径跟随，若尝试步数超过 $N_{\text{recover}}$ 仍未到达，则强制解除卡住状态并恢复原路径跟随。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 恢复步数上限 | $N_{\text{recover}}$ | steps | 25 | 路径跟随模式的最长恢复尝试步数 |

---

## 5 混合模式

混合模式在同一群体中按比例分配两种导航机制。代理生成时对每个代理抽取均匀随机数 $\xi_i \sim U(0,1)$，并以漫游比例 $W_R$ 分类：

$$\text{mode}_i = \begin{cases} \text{Exploring}, & \xi_i < W_R \\ \text{PathFollowing}, & \xi_i \geq W_R \end{cases}$$

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 漫游比例 | $W_R$ | — | 0.0 | $W_R=0$ 全为路径跟随；$W_R=1$ 全为探索 |

探索型代理与路径跟随型代理共用同一社会力场，彼此产生排斥作用，因此混合模式可用来研究“有目的行人流”与“漫游行人”之间的相互干扰。

---

## 6 兴趣点、停留行为与目的地

### 6.1 到达、停留与离开

兴趣点是可选的中间目标，其访问顺序与路径段顺序一致。代理到兴趣点距离小于 $r_{\text{interest}}$ 时进入停留状态，停留过程可视为**随机等待过程**：

1. 停留计数器 $c_i$ 从 0 开始逐时间步递增；期间代理速度置零、位置不变、跳过运动更新；
2. 每一步以概率 $p_{\text{leave}}$ 独立判定是否离开；
3. 若 $c_i \geq T_{\text{stay}}$ 则强制离开。

因此停留持续时间 $T$ 服从截断几何分布：

$$P(T = k) = (1 - p_{\text{leave}})^{k} p_{\text{leave}}, \quad k = 0, \dots, T_{\text{stay}}-1; \qquad P(T = T_{\text{stay}}) = (1 - p_{\text{leave}})^{T_{\text{stay}}}$$

期望停留步数为 $\mathbb{E}[T] = \sum_{k=0}^{T_{\text{stay}}-1} (1-p_{\text{leave}})^k = \frac{1-(1-p_{\text{leave}})^{T_{\text{stay}}}}{p_{\text{leave}}}$。离开后代理标记为“刚离开兴趣点”，推进至下一个兴趣点（或目的地），并避免在离开瞬间被立即重新判定为到达同一兴趣点。

到达目的地（距离小于 $r_{\text{dest}}$）的代理从仿真中移除。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 兴趣点强度 | $s_{\text{interest}}$ | — | 1.0 | 前往兴趣点阶段的强度因子 |
| 兴趣点半径 | $r_{\text{interest}}$ | m | 1.0 | 判定到达兴趣点的距离阈值 |
| 停留时长 | $T_{\text{stay}}$ | steps | 5 | 最大停留时间步数 |
| 离开概率 | $p_{\text{leave}}$ | — | 0.05 | 每步独立离开概率 |
| 目的地强度 | $s_{\text{dest}}$ | — | 1.0 | 前往目的地阶段的强度因子 |
| 目的地半径 | $r_{\text{dest}}$ | m | 1.0 | 判定到达目的地的距离阈值 |

### 6.2 强度因子

强度因子由代理当前所处阶段决定：尚有未访问兴趣点时取兴趣点强度 $s_{\text{interest}}$，否则取目的地强度 $s_{\text{dest}}$。该因子同时缩放期望速度与驱动力增益，可用于表达不同路段的吸引力差异（例如商业步行街与普通通道）。

### 6.3 返程行程

目的地设置可选择为每个正向代理同时生成一个返程代理。返程代理的路径为正向路径的逆向：起点为终点、目的地为原起点，兴趣点序列按第 3.3 节规则反转或保持。

---

## 7 代理生成与调度

每个生成点定义一个“模板代理”，仿真过程中按生成间隔 $\Delta t_{\text{spawn}}$（steps）周期性在该点生成新代理：

$$\Delta t_{\text{spawn}} : \quad \text{每 } \Delta t_{\text{spawn}} \text{ 步生成一个代理}, \quad t_{\text{spawn}}^{(0)} = \mathrm{rand}(0, \Delta t_{\text{spawn}})$$

首个代理的生成时刻在 $[0, \Delta t_{\text{spawn}}]$ 内均匀随机化，避免多个生成点同时释放代理造成不真实的同步涌入。仿真中同时存在的代理数受 $N_{\max}$ 约束。新生成代理继承模板的全部物理与感知参数，初始速度为零向量、初始运动方向为零向量，并绑定所属生成点的预计算路径。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 质量 | $m$ | kg | 65.0 | 行人质量 |
| 期望速度 | $v^{\text{des}}$ | m/s | 1.3 | 期望步行速度 |
| 最大速度 | $v^{\max}$ | m/s | 2.5 | 速度上限 |
| 身体半径 | $r$ | m | 0.3 | 等效圆柱半径 |
| 排斥强度 | $A$ | N | 3.0 | 行人间社会排斥幅值 |
| 视野角度 | $\alpha$ | rad | $\pi$ | 视野圆锥全角 |
| 视野距离 | $D^{\text{view}}$ | m | 20.0 | 最远可视距离 |
| 生成间隔 | $\Delta t_{\text{spawn}}$ | steps | 50 | 同一生成点的连续释放间隔 |
| 松弛时间 | $\tau$ | s | 0.5 | 驱动力响应时间常数 |
| 最大代理数 | $N_{\max}$ | — | 20 | 同时存在代理数上限 |

---

## 8 疏散分析

当给出闭合的疏散区域曲线时，仿真在每个时间步统计区域内的剩余代理数 $N_{\text{remain}}(t)$，并与初始位于区域内的代理数 $N_{\text{initial}}$ 比较。当

$$N_{\text{remain}}(t) \leq N_{\text{target}} = \left\lceil N_{\text{initial}}\,(1 - \eta_{\text{evac}}) \right\rceil$$

时判定疏散完成，记录疏散时间

$$t_{\text{evac}} = n_{\text{step}} \cdot \Delta t$$

其中 $n_{\text{step}}$ 为判定时刻的累计时间步数，$\eta_{\text{evac}}$ 为疏散完成率（默认 0.95）。区域内外判定使用 0.1 的几何容差。疏散时间可用于比较不同空间布局、出口宽度或障碍物布置下的疏散效率。

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| 疏散完成率 | $\eta_{\text{evac}}$ | — | 0.95 | 判定完成所需的已疏散比例 |
| 疏散时间 | $t_{\text{evac}}$ | s | — | 达到完成率所需时间 |

---

## 9 程序实现

### 9.1 模块结构

模块由四类对象协作完成计算：

- **数据对象**：`Agent`（个体状态与行为参数）、`Obstacle`（障碍物曲线与排斥参数，提供 `GetForce`）、完成序列规划后的路径折线；
- **配置组件**：代理生成器、目的地、兴趣点、障碍物、仿真设置，负责参数收集与校验，并将结果封装为对象；
- **模拟器**：路径跟随模拟器、探索模拟器、混合模拟器，分别实现对应的导航逻辑，共享同一套力学更新流程；
- **后处理**：代理解构（位置、速度、轨迹、视野扇形、状态等）与人群密度网格可视化。

### 9.2 坐标投影与平面假设

所有计算在 XY 平面上进行：代理位置、障碍物曲线、路径点与兴趣点在参与计算前均投影至 $Z=0$；速度与力向量只更新 X、Y 分量。这一简化与建筑平面尺度下行人运动的二维特征一致。

### 9.3 单个时间步的执行顺序

1. **生成调度**：检查各生成点的计时器，在满足间隔且未超过 $N_{\max}$ 时生成新代理；
2. **障碍物偏置曲线生成**（按需缓存）：对每个障碍物按导航偏移生成偏移曲线；
3. **逐代理状态处理**：更新运动方向；若处于兴趣点停留状态，执行离开判定并可能跳过后续运动；检测兴趣点与目的地到达；
4. **导航目标与期望速度**：路径跟随模式取当前路径点（惯性状态取运动方向）；探索模式在路径受阻或卡住时搜索引导点并构造惯性/引导合成速度；
5. **力学计算**：驱动力、障碍物排斥力、按三档分段计算的行人交互力、阻尼力求和；
6. **积分更新**：速度与位置显式更新，速度幅值截断，追加轨迹点；
7. **移除与清理**：移除到达目的地的代理，并清理其路径索引、惯性计数、停留计数等状态；路径跟随模式下对卡住代理执行恢复逻辑。

### 9.4 状态维护与数值稳健性

- 各模拟器为每个代理维护独立的惯性计数、停留计数、路径索引与引导点状态，以代理的唯一标识为键；
- 方向归一化前均进行长度阈值判断（0.001 m 或 0.001 m/s），避免零向量归一化；
- 路径可见性检验对端点相交与内部相交分别处理，采样点检验作为曲线求交的补充，二者取“或”作为不可见判据；
- 障碍物最近点查询由 Rhino `Curve.ClosestPoint` 完成，若查询失败则斥力为零距离（最大斥力）并保持方向为零向量，避免异常；
- 仿真设置与模板对象按需重置：重置开关被触发时清空当前代理表和各状态字典，重新初始化生成计时器与疏散统计。

### 9.5 可视化与输出

模拟器逐帧输出代理列表、轨迹点、当前步数、完成标志、总仿真时间与疏散时间。代理解构可输出轨迹、受力、速度、运动方向、视野扇形、状态文本（MOVING/STAYING/LEAVING）等。人群密度可视化将空间划分为规则方格（默认间距 2 m），统计每格代理数并换算为相对密度百分比，用于热图显示。

---

## 10 参数汇总

### 10.1 仿真设置

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Steps Per Iteration | $N_{\text{step}}$ | steps | 5 | 每次解算推进的时间步数 |
| Time Per Step | $\Delta t$ | s | 0.1 | 时间步长 |
| Recovery Steps | $N_{\text{recover}}$ | steps | 25 | 路径跟随模式卡住恢复上限 |
| Max Agents | $N_{\max}$ | — | 20 | 最大同时代理数 |
| Max Iteration Steps | — | steps | 0（不限） | 仿真总步数上限 |
| Guide Threshold | $\delta_{\text{guide}}$ | m | 1.0 | 路径点/引导点到达阈值 |
| Inertia Duration | $T_{\text{inertia}}$ | steps | 15 | 惯性持续步数 |
| Damping Coefficient | $\mu$ | — | 0.5 | 速度阻尼系数 |
| Navigation Offset | $\delta_{\text{nav}}$ | m | 0.5 | 障碍物导航偏置 |
| Evacuation Completion Ratio | $\eta_{\text{evac}}$ | — | 0.95 | 疏散完成比例 |
| Wander Ratio | $W_R$ | — | 0.0 | 混合模式漫游比例 |

### 10.2 个体与交互参数

| 参数 | 符号 | 单位 | 默认值 |
|:---|:---:|:---:|:---:|
| 质量 | $m$ | kg | 65.0 |
| 期望速度 | $v^{\text{des}}$ | m/s | 1.3 |
| 最大速度 | $v^{\max}$ | m/s | 2.5 |
| 身体半径 | $r$ | m | 0.3 |
| 排斥强度 | $A$ | N | 3.0 |
| 视野角度 | $\alpha$ | rad | $\pi$ |
| 视野距离 | $D^{\text{view}}$ | m | 20.0 |
| 生成间隔 | $\Delta t_{\text{spawn}}$ | steps | 50 |
| 松弛时间 | $\tau$ | s | 0.5 |
| 障碍物排斥强度 | $A_j$ | N | 500 |
| 障碍物作用距离 | $B_j$ | m | 0.2 |

---

## 11 参考文献

1. **Helbing, D., & Molnár, P.** (1995). Social force model for pedestrian dynamics. *Physical Review E*, 51(5), 4282–4286.
2. **Helbing, D., Farkas, I., & Vicsek, T.** (2000). Simulating dynamical features of escape panic. *Nature*, 407, 487–490.
3. **Hart, P. E., Nilsson, N. J., & Raphael, B.** (1968). A formal basis for the heuristic determination of minimum cost paths. *IEEE Transactions on Systems Science and Cybernetics*, 4(2), 100–107.
4. **Lozano-Pérez, T., & Wesley, M. A.** (1979). An algorithm for planning collision-free paths among polyhedral obstacles. *Communications of the ACM*, 22(10), 560–570.
5. **Moussaïd, M., Helbing, D., & Theraulaz, G.** (2011). How simple rules determine pedestrian behavior and crowd disasters. *Proceedings of the National Academy of Sciences*, 108(17), 6884–6888.
6. **Schadschneider, A., Chowdhury, S., & Nishinari, K.** (2010). *Stochastic Transport in Complex Systems: From Molecules to Vehicles*. Elsevier.
