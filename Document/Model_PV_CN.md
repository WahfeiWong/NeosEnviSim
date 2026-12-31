# 光伏（PV）辐射与发电性能模型

> NeosEnviSim v1.9.7.7 · 模型文档 · 本文以当前版本代码为唯一基准
> 核心实现：`Core/Rad&PVcore/`、`Core/ThermalComfortCore/HumanExposureModel.cs`、`Core/CommonCore/SolarGeometry.cs`、`Components/Energy/NeosRadSim.cs` 及设置组件

---

## 1 概述

本模块构成一条从气象驱动到交流侧发电量输出的完整光伏性能模拟链，以逐时 EPW 气象数据与三维建筑/植被环境为输入，依次求解太阳位置、遮挡与视角因子、倾斜面辐照度、双面组件背面辐照度、电池温度、温度修正效率、直流功率，以及经逆变器与 MPPT 模型转换后的交流功率。

各子模型的物理依据与文献来源如下：

| 子模型 | 物理内容 | 文献依据 |
|:---|:---|:---|
| 太阳位置 | 太阳天顶角/方位角 | Reda & Andreas (2004) NREL-SPA |
| 入射角修正 | 玻璃反射随入射角变化 | ASHRAE Handbook |
| 遮挡与视角因子 | 逆向射线追踪、分解视角因子 | 本模块方法 |
| 直射透射 | Beer-Lambert 冠层衰减、半透明透射率 | Ross (1981); Campbell & Norman (1998) |
| 天空散射 | 各向同性 / Perez 各向异性 | Liu & Jordan (1963); Perez et al. (1987, 1990) |
| 双面增益 | 视角因子 + 规则阵列行间遮挡修正 | Marion et al. (2017) |
| 组件温度 | Faiman 与 NOCT 热平衡模型 | Faiman (2008); IEC 61215-1 |
| 效率温度修正 | 线性功率温度系数 | IEC 60891 |
| 逆变器/MPPT | PVWatts 部分负载效率曲线与组串电压窗口 | Dobos (2012); King et al. (2004) |

模型统一采用**毛面积约定**：面元面积 $A$ 为组件毛面积（含边框与间隙），组件效率 $\eta$ 定义为相对于毛面积的效率，因此由辐照度与毛面积直接得到功率时不再重复乘入有效面积比。双面增益同样以毛面积为基准。

---

## 2 太阳位置与几何

### 2.1 太阳位置（NREL-SPA）

时段内每一时刻的太阳位置由 NREL 太阳位置算法（SPA）求取。EPW 记录中 Hour=1、Minute=60 代表 00:00–01:00 区间，模型取该小时的**中点时刻**（即整点加 30 min）计算太阳位置，以匹配逐时辐照度的区间平均含义。输入量包括年、月、日、时、分、秒、时区、经纬度、海拔、大气压力、干球温度，以及随年份估计的大气修正量 $\Delta T$（`EstimateDeltaT`）， $\Delta U_1 = 0$。输出太阳天顶角 $Z$ 与方位角（天文惯例：0°=南，顺时针）。

当 $Z \geq 90.8334^{\circ}$（含大气折射的日落阈值）时判定为夜间，该小时所有辐射量、发电量置零，电池温度取环境温度。

### 2.2 太阳方向向量

将天文方位角转换为地理方位角 $A = A_{\text{astro}} + 180^{\circ} \pmod{360^{\circ}}$（0°=北，顺时针），并在局部坐标系（X=东，Y=北，Z=上）中构造指向太阳的单位向量：

$$\vec{s} = \left(\sin A \sin Z,\; \cos A \sin Z,\; \cos Z\right)$$

### 2.3 倾斜角与入射角

面元法向 $\vec{n}$ 的单位化向量决定其倾斜角 $\beta$（0°=水平，90°=竖直）：

$$\beta = \arccos\left(\left|\vec{n} \cdot \hat{z}\right|\right)$$

入射角 $\theta$ 由太阳方向与法向的夹角给出：

$$\cos\theta = \vec{n} \cdot \vec{s}, \qquad \theta = \arccos(\cos\theta) \in [0, \pi]$$

仅当 $\cos\theta > 0$ 时，该面元正面才有直射辐射。

### 2.4 入射角修正（IAM）

直射辐射经玻璃盖板反射后存在入射角相关的损失，采用 ASHRAE 简化式：

$$\text{IAM}(\theta) = \max\!\left(0,\; \min\!\left(1,\; 1 - b_0\left(\frac{1}{\cos\theta} - 1\right)\right)\right)$$

当 $\cos\theta \leq 0.01$ 时 $\text{IAM} = 0$。系数 $b_0$ 取典型值 0.05（普通光伏玻璃），减反射镀膜约 0.03。

---

## 3 遮挡与视角因子

### 3.1 半球均匀采样

天空半球采样采用 Fibonacci 球面螺旋生成**恰好 $N$ 个**上半球方向，按等立体角原则使 $z$ 在 $[0,1]$ 上均匀分布：

$$z_i = 1 - \frac{i + 0.5}{N}, \quad r_i = \sqrt{1 - z_i^2}, \quad \varphi_i = \varphi_g \, i$$

其中 $\varphi_g = \pi(3-\sqrt{5})$ 为黄金角（约 $2.39996$ rad）。与“先全球面采样再按 $z>0$ 过滤”的做法相比，该方案保证所有样本均落在上半球且无天顶偏置，对于 $N=500$ 的默认设置可分辨约 0.2% 的视角因子变化。

所有面元共用同一组**固定于世界坐标系**的上半球天空方向。对每个面元仅考察落在其正面半球内的天空方向 $\vec{d}\cdot\vec{n} \geq 0.001$，但归一化分母始终为天空半球总样本数 $N$（而非面元局部半球内的有效方向数）。

### 3.2 分解视角因子

视角因子按固定天空半球定义： $F_{\text{SVF}}$ 为面元在无遮挡或有遮挡（含阵列自遮挡）时看到**固定天空半球**的比例。设 $N$ 为天空半球总采样方向数，对面元正面半球内的天空方向按遮挡类型划分为四个互斥类别，各类计数均除以 $N$：

$$F_{\text{SVF}} = \frac{N_{\text{sky}}}{N}, \quad F_{\text{OVF,opaque}} = \frac{N_{\text{opaque}}}{N}, \quad F_{\text{TVF}} = \frac{N_{\text{tree}}}{N}, \quad F_{\text{TRVF}} = \frac{N_{\text{trans}}}{N}$$

| 符号 | 含义 | 对应障碍物 |
|:---:|:---|:---|
| $F_{\text{SVF}}$ | 天空视角因子，射线未被遮挡 | — |
| $F_{\text{OVF,opaque}}$ | 不透光障碍物视角因子 | 建筑、其他光伏组件（视为不透光） |
| $F_{\text{TVF}}$ | 树木视角因子 | 树木细节网格（TreeDetail） |
| $F_{\text{TRVF}}$ | 半透明视角因子 | 半透明遮阳网格（TranslucentShade） |

四个分量之和等于天空半球落在面元正面半球内的几何份额 $F_{\text{geom}}^{\text{front}}$（仅对朝上的面元， $\theta=\arccos(n_z)$ 为法向与天顶的夹角，数值上等于倾角 $\beta$）：

$$F_{\text{SVF}} + F_{\text{OVF,opaque}} + F_{\text{TVF}} + F_{\text{TRVF}} = F_{\text{geom}}^{\text{front}} = 1-\frac{\theta}{\pi}$$

无遮挡时 $F_{\text{SVF}} = 1-\beta/\pi$：水平面（ $\beta=0$）为 1，竖直面（ $\beta=\pi/2$）为 0.5，倾斜面小于 1。背面以 $-\vec{n}$ 执行同样的采样与分类，其几何份额为 $F_{\text{geom}}^{\text{rear}} = \theta/\pi$，无遮挡时 $F_{\text{SVF,rear}} = \beta/\pi$：水平面背面为 0，竖直面为 0.5，无遮挡时正背面之和为 1。代码中 $F_{\text{geom}}$ 取同一批采样方向中落在面元半球内的计数占比 $N_{\text{valid}}/N$。

为便于按倾斜面基准辐照度加权，定义相对于“面元可见天空几何份额”的遮挡比：

$$\kappa_i = \frac{F_i}{F_{\text{geom}}}, \quad i \in \{\text{SVF}, \text{OVF}, \text{TVF}, \text{TRVF}\}$$

无遮挡时 $\kappa_{\text{SVF}} = 1$，与倾角无关；有遮挡时 $\kappa_{\text{SVF}}$ 为面元可见天空部分中未被遮挡的比例。

**分类优先级**：同一方向若同时与多类障碍物相交，按“不透光 > 树木细节 > 半透明遮阳”归类，从而避免建筑后的树冠被错误计入植被透射类别。简化冠层网格（TreeCanopy）仅用于 Beer-Lambert 路径长度与漫射特征厚度，**不参与**视角因子遮挡判定。

射线起点沿面元法向偏移 $d_{\text{off}}$（默认 0.01 m），以交点距离 $t \in (0.001,\, d_{\max}]$ 判定相交， $d_{\max}$ 为最大追踪距离（默认 10000 m）。

### 3.3 直射透射因子

传统遮挡判定为二值（可见/不可见）。为刻画植被与半透明材料的**部分透射**，模型对每个面元沿太阳方向发射射线，计算累积直射透射因子 $\tau_{\text{DNI}}$：

$$\tau_{\text{DNI}} = \tau_{\text{opaque}} \cdot \tau_{\text{tree}} \cdot \tau_{\text{trans}}$$

其中：

- **不透光障碍物**：任一不透光网格相交即 $\tau_{\text{DNI}} = 0$（完全阻挡，优先级最高，其后障碍物不再考虑）；
- **树木冠层**：若射线与任一树木细节网格相交，则按 Beer-Lambert 定律沿射线穿越简化冠层网格的路径长度 $s$ 衰减：

$$\tau_{\text{tree}} = \exp\left(-k_c \cdot \text{LAD} \cdot s\right)$$

其中 $k_c$ 为消光系数， $\text{LAD}$ 为叶面积密度， $s$ 为射线在各冠层网格内穿行弦长之和：

$$s = \sum_{m} \left(t_{\max}^{(m)} - t_{\text{entry}}^{(m)}\right)$$

若射线起点已位于该冠层内（交点数为奇数），取 $t_{\text{entry}} = 0$；对每个冠层网格分别累计路径，避免把不同树冠之间的空气计入冠层厚度。

- **半透明遮阳**：射线每与一个半透明网格相交，透射率乘以材料透射率 $\tau_{\text{mat}}$，即 $\tau_{\text{trans}} = \tau_{\text{mat}}^{\,n_{\text{hit}}}$。

**多种障碍物并存时透射率相乘**，与物理上“依次穿过若干衰减层”的过程一致：例如先穿过一层透射率 0.3 的遮阳、再穿过透射率 0.6 的树冠，总透射为 0.18。

**光伏阵列自身参与遮挡**：直射计算时将全部光伏组件网格并入不透光障碍物集合（与视角因子计算中将其他组件视为不透光遮挡一致），因此行间与组件间的相互遮挡会同时作用于直射与散射分量。直射射线自面元中心发出、不做法向偏移，射线起点所在面元由求交距离阈值 $t > 0.001$ m 排除，从而避免自遮挡。冠层路径长度由射线与各简化冠层网格的全部交点统计：对每个网格取落在 $(0.001, d_{\max}]$ 内的交点，若交点数为奇数（起点位于冠层内）则取入射距离为 0，否则取最小交点距离为入射距离，以最大交点距离减之即得该网格内的弦长。

日照时数（sunshine hour）按几何可见性统计：当 $\tau_{\text{DNI}} > 0.001$、 $\cos\theta > 0$ 且 $I_{\text{DN}} > 0$ 时，认为太阳从正面可见，累计该时刻步长；背面同理，以 $-\cos\theta > 0$ 且背面射线未被遮挡为判定条件。

### 3.4 简化遮挡的适用范围

分解视角因子与直射透射本质上都是“沿单一方向的一次射线”，不包含多次散射与透射后的漫射再分布。因此模型假设：

1. 树木冠层在透射方向上是光学均匀的 Beer-Lambert 介质，用单一 $\text{LAD}$ 与 $k_c$ 表征；
2. 半透明遮阳材料透射率与入射角无关（固定 $\tau_{\text{mat}}$）；
3. 建筑表面不透明且不产生反射（地面反射由第 4.3 节的解析式单独处理）。

---

## 4 倾斜面辐照度

面元正面总辐照度由直接、散射与地面反射三部分组成：

$$G_{\text{front}} = G_{\text{dir}} + G_{\text{diff,eff}} + G_{\text{gr}}$$

### 4.1 直接辐射

$$G_{\text{dir}} = I_{\text{DN}} \cdot \max(0, \cos\theta) \cdot \text{IAM}(\theta) \cdot \tau_{\text{DNI}}$$

当 $I_{\text{DN}} \leq 0$、 $\cos\theta \leq 0$ 或 $\tau_{\text{DNI}} \leq 0.001$ 时 $G_{\text{dir}} = 0$。

### 4.2 散射辐射

首先求取整个天空半球在倾斜面上的漫射辐照度基准值 $G_{\text{diff,base}}$（下述两种模型之一），再按遮挡比 $\kappa_i = F_i / F_{\text{geom}}^{\text{front}}$ 进行加权：

$$G_{\text{diff,eff}} = G_{\text{diff,base}} \left( \kappa_{\text{SVF}} + \kappa_{\text{TVF}} \cdot \tau_{\text{tree},l} + \kappa_{\text{TRVF}} \cdot \tau_{\text{mat}} \right)$$

其中 $G_{\text{diff,base}}$ 已包含倾斜面的倾角因子 $(1+\cos\beta)/2$，因此加权因子采用以面元可见天空几何份额归一化的遮挡比 $\kappa_i$：无遮挡时 $\kappa_{\text{SVF}} = 1$，倾斜面散射退化为标准各向同性或 Perez 基准值；全部被遮挡时 $\kappa_{\text{SVF}} = 0$。植被漫射透射因子 $\tau_{\text{tree},l} = \exp(-k_c \cdot \text{LAD} \cdot l)$， $l$ 为**特征冠层厚度**，取所有简化冠层网格联合包围盒的竖向尺度：

$$l = \max\left(0,\; Z_{\max} - Z_{\min}\right)$$

不透光障碍物所遮挡的方向（ $\kappa_{\text{OVF,opaque}}$）对散射无贡献，故不出现在上式中。

**各向同性模型（Liu & Jordan, 1963）**：

$$G_{\text{diff,iso}} = I_{\text{DH}} \cdot \frac{1 + \cos\beta}{2}$$

**Perez 各向异性模型（Perez et al., 1990）**：

$$G_{\text{diff,Perez}} = I_{\text{DH}} \left[ (1 - F_1)\frac{1 + \cos\beta}{2} + F_1 \frac{a}{b} + F_2 \sin\beta \right]$$

其中：

$$a = \max(0, \cos\theta), \qquad b = \max\!\left(\cos 85^{\circ},\; \cos Z\right)$$

天空亮度参数 $\varepsilon$ 与大气清澈度参数 $\Delta$：

$$\varepsilon = \frac{(I_{\text{DH}} + I_{\text{DN}})/I_{\text{DH}} + 5.535 \times 10^{-6} Z^3}{1 + 5.535 \times 10^{-6} Z^3}, \qquad \Delta = \frac{I_{\text{DH}} \, m}{1367}, \quad m = \frac{1}{\cos Z}$$

环日系数 $F_1$ 与地平线系数 $F_2$：

$$F_1 = \max\!\left(0,\; f_{11} + f_{12}\Delta + f_{13} Z_{\text{rad}}\right) \cdot c_{\text{cs}}, \qquad F_2 = \left(f_{21} + f_{22}\Delta + f_{23} Z_{\text{rad}}\right) \cdot c_{\text{hb}}$$

其中 $Z_{\text{rad}} = Z\pi/180$， $c_{\text{cs}}$、 $c_{\text{hb}}$ 分别为环日与地平线增亮缩放系数（默认 1.0）。按 Perez 原文，仅对 $F_1$ 作非负截断， $F_2$ 允许为负（表征地平线变暗）。系数 $(f_{1j}, f_{2j})$ 按 $\varepsilon$ 的 8 个区间取值（Perez et al., 1990, Table 1）：

| 档位 | $\varepsilon$ 区间 | $f_{11}$ | $f_{12}$ | $f_{13}$ | $f_{21}$ | $f_{22}$ | $f_{23}$ |
|:---:|:---:|:---:|:---:|:---:|:---:|:---:|:---:|
| 1 | $<1.065$ | −0.008 | 0.588 | −0.062 | −0.060 | 0.072 | −0.022 |
| 2 | $1.065$– $1.230$ | 0.130 | 0.683 | −0.151 | −0.019 | 0.066 | −0.029 |
| 3 | $1.230$– $1.500$ | 0.330 | 0.487 | −0.221 | 0.055 | −0.064 | −0.026 |
| 4 | $1.500$– $1.950$ | 0.568 | 0.187 | −0.295 | 0.109 | −0.152 | −0.014 |
| 5 | $1.950$– $2.800$ | 0.873 | −0.392 | −0.362 | 0.226 | −0.462 | 0.001 |
| 6 | $2.800$– $4.500$ | 1.132 | −1.237 | −0.412 | 0.288 | −0.823 | 0.056 |
| 7 | $4.500$– $6.200$ | 1.060 | −1.600 | −0.359 | 0.264 | −1.127 | 0.131 |
| 8 | $\geq 6.200$ | 0.678 | −0.327 | −0.250 | 0.156 | −1.377 | 0.251 |

**模型选择与回退规则**：

1. 若未启用 Perez 模型，或 $I_{\text{DH}} \leq 0$，直接使用各向同性模型；
2. 若 $Z \geq 90^{\circ}$，或 $I_{\text{GH}} > 0$ 且 $I_{\text{DH}}/I_{\text{GH}} < \eta_{\text{dd}}$（默认 0.01），Perez 公式在低散射比下趋于数值不稳定，回退为各向同性；
3. 当 $\kappa_{\text{SVF}} < 0.3$ 时，可见天空斑块过小、各向异性结构失去意义，采用各向同性基准并按遮挡比加权（城市峡谷场景的工程处理）。

### 4.3 地面反射

未考虑遮挡的解析地面反射：

$$G_{\text{gr}} = I_{\text{GH}} \cdot \rho_g \cdot \frac{1 - \cos\beta}{2}$$

$\rho_g$ 为地面反照率（默认 0.2；草地约 0.2、混凝土约 0.3、雪面 0.6–0.8）。

### 4.4 总辐照度

$$G_{\text{front}} = \max\!\left(0,\; G_{\text{dir}} + G_{\text{diff,eff}} + G_{\text{gr}}\right)$$

逐时结果以小时步长累计：EPW 逐时辐照度数值上等同于该小时的平均 W/m²，因此按 1 h 步长累加后，累计值在数值上即为 Wh/m²。

---

## 5 双面光伏模型

### 5.1 背面辐照度

背面辐照度由地面反射、天空漫射与（太阳位于组件背面时的）直射三部分组成，采用视角因子形式（Marion et al., 2017 的简化工程模型）：

$$G_{\text{rear}} = \left( I_{\text{GH}}\,\rho_g\,F_{r\to g}\,S_f + I_{\text{DH}}\,F_{r\to \text{sky}}\,\kappa_{\text{SVF,rear}} + \max(0, I_{\text{DN}})\max(0,\cos\theta_r)\,S_f \right) f_{\text{rg}}$$

其中：

$$F_{r\to g} = \frac{1+\cos\beta}{2}, \qquad F_{r\to \text{sky}} = \frac{1-\cos\beta}{2}$$

- $\cos\theta_r = (-\vec{n}) \cdot \vec{s}$ 为太阳对背面法向的入射余弦，仅当太阳位于组件背面时非零；
- $\kappa_{\text{SVF,rear}} = F_{\text{SVF,rear}} / F_{\text{geom}}^{\text{rear}}$ 为背面天空遮挡比（ $F_{\text{geom}}^{\text{rear}} = \beta/\pi$），由第 3.2 节背面射线追踪得到，无遮挡时等于 1；水平面 $\beta=0$ 时背面没有天空方向， $F_{r\to\text{sky}}=0$ 且该项为 0。它不使用 $(1-F_{\text{SVF}})$ 近似——后者隐含“正面被挡即可从背面看到”的错误假设；
- $f_{\text{rg}}$ 为背面辐照经验修正因子（默认 1.0）；
- $S_f$ 为**行间遮挡修正因子**，用于估计相邻排组件对地面反射与背面直射的遮挡：

$$S_f = \text{clip}\!\left(\frac{1}{1 + 0.5\,(H/D)\sin\beta},\; 0.1,\; 1.0\right)$$

其中 $H$ 为组件质心离地高度， $D$ 为行间距。宽高比 $H/D$ 越大（排布越密、组件越高）， $S_f$ 越小。当 $D \leq 0.01$ m 或 $H \leq 0.01$ m（几何未定义）时取 $S_f = 1$。

**适用范围说明**： $S_f$ 基于**规则无限阵列**假设（各行等高、等间距、平行布置、地面为无限水平面）。对于任意排布的实际几何，模型将自动推断 $H$ 与 $D$ 并尽量减小失配，但仍属工程近似；若需要严格的背面地面反射遮挡，需要从每个背面面元向地面发射射线并与所有组件网格求交，计算代价高且需显式地面定义。当阵列不规则时，可将 $D$ 设为 100 m 以关闭行间遮挡修正。

### 5.2 背面发电

背面直流功率按毛面积与正面温度修正效率折算，并乘以双面系数：

$$P_{\text{rear}} = G_{\text{rear}} \cdot A \cdot \eta(T_{\text{cell}}) \cdot \phi_{\text{bi}}$$

其中 $A$ 为毛面积， $\phi_{\text{bi}}$ 为双面系数（背面/正面效率之比，默认 0.7，典型 0.65–0.90）。由于 $\eta$ 已按毛面积定义，`ActiveAreaRatio` 不在此处重复乘入（取 1.0）。双面增益比可用于报告：

$$\text{BG} = \text{clip}\!\left(\frac{G_{\text{rear}}}{G_{\text{front}}}\,\phi_{\text{bi}},\; 0,\; 1\right)$$

背面辐照同时以 $\phi_{\text{bi}}$ 折算计入电池热平衡的吸热辐照：

$$G_{\text{cell}} = G_{\text{front}} + \phi_{\text{bi}} \cdot G_{\text{rear}}$$

即双面组件背面吸收的辐射同样参与组件升温。

### 5.3 阵列几何自动推断

当行间距 $D$ 或组件高度 $H$ 设为负值（默认 $-1$）时，由输入几何自动推断。推断以**组件为单元**（某块组件所有面元中心与法向的均值作为一个样本），避免把同一块组件内部的面元间距误当作行距。

- **组件高度**： $H = \overline{Z} - Z_{\min}$，截断至 $[0.1, 50]$ m；
- **行距**：以平均法向的水平投影作为行间分离方向 $\hat{r} = \text{normalize}(\bar{n}_x, \bar{n}_y, 0)$（对于南向倾斜阵列，相邻排沿法向水平投影方向排布，而排内组件沿垂直于该方向排列），将各组件中心投影到 $\hat{r}$ 上排序，取相邻投影差（ $> 0.01$ m）；对间距样本采用四分位距（IQR）准则剔除离群值后取均值（样本不足时取中位数），截断至 $[0.5, 50]$ m；
- **置信度**：由间距变异系数 $\text{CV} = \sigma/\mu$ 给出 $\text{confidence} = \text{clip}(1 - 2\,\text{CV},\; 0.1,\; 1.0)$；推断失败时回退 $D = 2.0$ m、 $H = 1.0$ m。

---

## 6 组件温度与效率修正

### 6.1 Faiman 模型

当风速数据有效时优先采用 Faiman（2008）热平衡模型：

$$T_{\text{cell}} = T_a + \frac{G_{\text{cell}}}{U_0 + U_1 v_w}$$

其中 $T_a$ 为环境温度（°C）， $v_w = \max(0, v_{\text{EPW}} \cdot f_w)$ 为风速（m/s， $f_w$ 为风速修正因子，默认 1.0）， $U_0$、 $U_1$ 为与安装方式相关的热损失系数：

| 安装方式 | $U_0$ [W/(m²·K)] | $U_1$ [W/(m²·K)/(m/s)] | 物理特征 |
|:---:|:---:|:---:|:---|
| FreeStanding（独立支架） | 25.0 | 6.84 | 背通风最好，温度最低 |
| RoofMounted（屋顶安装） | 20.0 | 5.70 | 有背通风间隙 |
| BuildingIntegrated（BIPV） | 15.0 | 4.50 | 背通风受限，温度最高 |
| Concentrator（聚光） | 30.0 | 8.00 | 主动冷却 |

$U_0$ 表征恒定散热（导热、自然对流、辐射）， $U_1 v_w$ 表征随风速增长的强迫对流散热。分母下限保护为 0.1 W/(m²·K)。

### 6.2 NOCT 模型

当风速缺失或选用“无风速修正”时，采用 NOCT 模型：

$$T_{\text{cell}} = T_a + \frac{\text{NOCT} - 20}{800} \cdot G_{\text{cell}} \cdot R_{\text{th}}$$

其中 NOCT 为标准测试条件（800 W/m²、20 °C、1 m/s）下的标称工作电池温度（默认 45 °C）。由于 NOCT 是在约 10% 效率的参考组件上测得的，而高效率组件的产电比例更高、产热更少，模型以热比修正温升（而非绝对温度）：

$$R_{\text{th}} = \text{clip}\!\left(\frac{1 - \eta_{\text{STC}}}{1 - \eta_{\text{ref}}},\; 0.5,\; 2.0\right)$$

$\eta_{\text{ref}}$ 为 NOCT 测量时的参考效率（默认 0.10）。

### 6.3 模型选择

统一温度选择器的判定规则为：

$$T_{\text{cell}} = \begin{cases} \text{Faiman}(T_a, G_{\text{cell}}, v_w, \text{mount}) & v_w > 0.01 \ \text{and}\ \text{mount} \neq \text{NoWindCorrection} \\[4pt] \text{NOCT}(T_a, G_{\text{cell}}, \text{NOCT}, \eta, \eta_{\text{ref}}) & \text{otherwise} \end{cases}$$

将风速阈值设为 0.01 m/s，是为了把 EPW 缺失值（被截断为 0）与真实静风区分开：缺失风速时退回 NOCT，而不是代入 $v_w=0$ 的 Faiman 模型给出不切实际的高温。核心库亦提供 Sandia 经验式 $T_{\text{module}} = T_a + G\,e^{a + b v_w}$、 $T_{\text{cell}} = T_{\text{module}} + (G/1000)\,\Delta T$（King et al., 2004；默认 $a=-3.47$、 $b=-0.0594$、 $\Delta T=3$ °C），作为可替换的实现。

### 6.4 温度修正效率

$$\eta(T_{\text{cell}}) = \eta_{\text{STC}} \cdot \max\!\left(0,\; 1 + \gamma\,(T_{\text{cell}} - 25)\right)$$

其中 $\eta_{\text{STC}}$ 为 STC 效率（默认 0.20）， $\gamma$ 为最大功率温度系数：输入为百分数（默认 $-0.4$ %/°C）时 $\gamma = \gamma_{\%}/100$，否则直接取绝对值（如 $-0.004$ /°C）。晶体硅典型范围 $-0.35$ 至 $-0.45$ %/°C。当关闭温度模型时， $T_{\text{cell}}$ 取环境温度且效率不修正。

### 6.5 直流功率

正面直流发电量（按小时步长）：

$$E_{\text{DC,front}} = \frac{G_{\text{front}} \cdot A \cdot \eta(T_{\text{cell}})}{1000} \cdot (1 - f_{\text{loss}})$$

背面：

$$E_{\text{DC,rear}} = \frac{P_{\text{rear}}}{1000} \cdot (1 - f_{\text{loss}})$$

总直流 $E_{\text{DC}} = E_{\text{DC,front}} + E_{\text{DC,rear}}$。 $f_{\text{loss}}$ 为系统损失因子（默认 0.14，即 14%），用于覆盖模型未显式刻画的损失：积灰、失配、直流/交流线损、连接件、光致衰减、可用率、积雪与老化等；遮挡、温度、IAM、逆变器与双面增益已由模型分别计算，**不应**重复计入 $f_{\text{loss}}$。

---

## 7 逆变器与 MPPT 模型

### 7.1 组串配置

真实光伏系统的组串块数在安装时固定，不随运行温度逐时改变。模型仅在初始化时按 STC 条件确定单串组件数 $N_s$（当输入 $N_s \leq 0$），并以 `ref` 参数在逐时循环中保持固定，避免同一配置对象在多个组件间被修改。

设 MPPT 窗口为 $[V_{\min}, V_{\max}]$，单块组件 STC 参数为 $V_{\text{mp}}, V_{\text{oc}}$，电压温度系数 $\gamma_V$、 $\gamma_{V_{\text{oc}}}$。以冷态（ $-10$ °C）开路电压不超绝对上限、热态（ $70$ °C）工作电压不低于下限为硬约束，取 MPPT 窗口中心为目标电压：

$$N_{\max}^{\text{Voc}} = \left\lfloor \frac{V_{\max} + 100}{V_{\text{oc}}\left(1 + \gamma_{V_{\text{oc}}}(-10 - 25)\right)} \right\rfloor, \quad N_{\max}^{\text{STC}} = \left\lfloor \frac{V_{\max}}{V_{\text{mp}}} \right\rfloor$$

$$N_{\min}^{\text{hot}} = \left\lceil \frac{V_{\min}}{V_{\text{mp}}\left(1 + \gamma_V(70 - 25)\right)} \right\rceil, \quad N_{\text{mid}} = \left\lfloor \frac{(V_{\min}+V_{\max})/2}{V_{\text{mp}}} \right\rfloor$$

$$N_s = \max\!\left(1,\; \max\!\left(N_{\min}^{\text{hot}},\; \min\!\left(\min(N_{\max}^{\text{Voc}}, N_{\max}^{\text{STC}}),\; N_{\text{mid}}\right)\right)\right)$$

### 7.2 电压窗口与过压保护

逐时按电池温度修正实际组串电压（工作点与开路点）：

$$V_{\text{string}} = N_s \, V_{\text{mp}} \left[1 + \gamma_V (T_{\text{cell}} - 25)\right]$$

$$V_{\text{oc,string}} = N_s \, V_{\text{oc}} \left[1 + \gamma_{V_{\text{oc}}} (T_{\text{cell}} - 25)\right]$$

保护判定：

1. **启动过压保护**：若 $V_{\text{oc,string}} > V_{\max} + 100$ V（逆变器绝对直流耐压上限高于 MPPT 上限的裕量），逆变器拒绝启动，输出置零；
2. **MPPT 窗口**：若 $V_{\text{string}} < V_{\min}$ 或 $V_{\text{string}} > V_{\max}$，固定组串无法跟踪最大功率点，输出置零。

### 7.3 PVWatts 部分负载效率

DC–AC 转换采用 PVWatts v5 归一化效率曲线（Dobos, 2012）。定义归一化直流输入：

$$\zeta = \frac{P_{\text{DC}}}{P_{\text{DC0}}}, \qquad P_{\text{DC0}} = \frac{P_{\text{ac,rated}}}{\eta_{\text{nom}}}$$

部分负载比 $\text{PLR}$ 为分段函数：

$$\text{PLR}(\zeta) = \begin{cases}
-0.0162\,\zeta - \dfrac{0.0059}{\zeta} + 0.9858, & 0.01 \leq \zeta \leq 1.2 \\[8pt]
\dfrac{\zeta}{0.01} \cdot \text{PLR}(0.01), & \zeta < 0.01 \\[8pt]
\text{PLR}(1.2) \cdot \left[1 - 0.05\,(\zeta - 1.2)\right], & \zeta > 1.2
\end{cases}$$

$\zeta \in [0.01, 1.2]$ 区间内 PLR 截断至 $[0,1]$。由于多项式在 $\zeta = 1$ 处的值为 0.9637，运行效率按该参考值归一化，使额定功率点处效率等于标称效率：

$$\eta_{\text{op}} = \text{clip}\!\left(\frac{\eta_{\text{nom}} \cdot \text{PLR}}{0.9637},\; 0,\; 0.99\right), \qquad P_{\text{AC}} = P_{\text{DC}} \cdot \eta_{\text{op}}$$

当 `EnableInverterModel = false` 时直接取 $P_{\text{AC}} = P_{\text{DC}}$。

### 7.4 削峰与待机损耗

- **交流削峰**：最大允许交流功率 $P_{\text{AC,max}} = P_{\text{ac,rated}} \cdot r_{\text{clip}}$（ $r_{\text{clip}}$ 默认 1.0）。若 $P_{\text{AC}} > P_{\text{AC,max}}$，则令 $P_{\text{AC}} = P_{\text{AC,max}}$ 并记录削峰损失：
$$P_{\text{clip}} = P_{\text{AC}} - P_{\text{AC,max}}$$
- **待机损耗**：若 $P_{\text{DC}} \leq 0$ 输出为 0；若 $P_{\text{AC}} < P_{\text{tare}}$（默认 5 W，控制电路夜間负载），输出置零，避免负能量累计。

### 7.5 逐时聚合与逐面元分配

系统级交流转换以整个系统逐时聚合进行：先由逐时总面积直流电量折算平均直流功率

$$P_{\text{DC,h}} = \frac{E_{\text{DC}}(h) \cdot 1000}{\Delta t_h}$$

再由第 7.2–7.4 节求 $P_{\text{AC,h}}$，得到系统逐时交流电量 $E_{\text{AC}}(h) = P_{\text{AC,h}}/1000 \cdot \Delta t_h$。面元级交流输出按该时刻系统转换效率因子等比例分配：

$$f_{\text{AC}}(h) = \frac{P_{\text{AC,h}}}{P_{\text{DC,h}}}, \qquad E_{\text{AC},i}(h) = f_{\text{AC}}(h) \cdot E_{\text{DC},i}(h)$$

并分别记录逆变器损失（按 $\sum_h \max(0, E_{\text{DC}} - E_{\text{AC}})$ 累计）与削峰损失。

---

## 8 系统运行与时间处理

- **时间范围与跨年**：由时间设置给出起始与结束的年内小时序号（HOY）。若结束 HOY 小于起始 HOY，则视为跨年区间，以取模方式环绕枚举：
$$\text{hoy}_k = (\text{hoy}_{\text{start}} + k) \bmod N_{\text{hours}}, \qquad k = 0, \dots, N-1$$
- **夜间与无辐照时段**：当 $I_{\text{DN}} \leq 0$ 且 $I_{\text{DH}} \leq 0$，或 SPA 计算失败，或 $Z \geq 90.8334^{\circ}$ 时，该时段所有逐时数组仍写入 0 值以保持逐时序列对齐（尤其保证正背面数组长度一致），电池温度记为环境温度。
- **EPW 契约**：当前实现以逐时 EPW 记录为输入基准（每条记录代表 1 h 的区间平均辐照度，内点采样时刻为整点加 30 min），时间步长 $\Delta t_h$ 由 EPW 记录的时间步信息给出。
- **系统损失**： $f_{\text{loss}}$ 被截断至 $[0,1]$，作用因子为 $1 - f_{\text{loss}}$，同时作用于正面与背面直流电量。

---

## 9 程序实现

### 9.1 计算流程

1. **参数解析**：读取 EPW、ObstacleSet、测量面（Brep）、各设置对象；若未提供则采用默认配置对象。
2. **网格化**：对每个 Brep 的每个有效面调用 `FaceMesher.CreateGriddedMesh` 以网格分辨率 $r_{\text{grid}}$（默认 0.5 m）生成规则网格；按 `BrepMeshing.ShouldFlipNormals` 统一法向，提取每个面元的中心、法向、面积与倾斜角。
3. **障碍物构建**：由 ObstacleSet 组装视角因子网格（不透光 + 树木细节 + 半透明）与直射网格；将光伏网格并入直射计算的不透光障碍物集合。
4. **几何推断**：若启用双面且 $D$ 或 $H$ 为负，则按第 5.3 节推断。
5. **视角因子**：`CalculateSVF` 以天空半球总样本数为分母计算正面四个分解视角因子；双面模式下 `CalculateRearSVF` 以同一分母计算背面四个分解视角因子（水平面背面视角因子为 0）。按组件（外层面板）并行，`Parallel.For` 内以异常捕获兜底为“完全遮挡”（天空视角因子置 0，障碍物视角因子取几何份额）。
6. **逐时循环**：夜间判定 → SPA → 太阳向量 → 批量直射透射因子 → 逐面元辐照度、背面辐照度、电池温度、效率、直流电量 → 系统级逆变器转换 → 面元级交流分配。
7. **结果组织**：写入 `RadiationSimulationResult` 并以固定区域文化（`InvariantCulture`）输出至输出文件夹的分类结果文件；读取组件解析这些文件时进行三角形条目判定与空条目清理，保证逐时序列一致。

### 9.2 数值与实现细节

- 太阳位置与光照角度在 SI 单位与弧度/角度之间显式换算，所有 $\cos/\sin$ 均以截断防止 $\arccos$ 定义域溢出；
- 直射透射因子采用 `HumanExposureModel.CalculateDNIExposureFactorsBatch` 批量并行求解，调用时体高与采样点数分别取 0 和 1，即射线原点为面元中心本身、不做法向偏移，自相交由 $t>0.001$ m 阈值排除，最大追踪距离取阴影射线距离上限；
- 遮挡判定使用 RhinoCommon `Intersection.MeshRay`（距离区间 $(0.001, d_{\max}]$），冠层路径长度使用 `Intersection.MeshLine` 求全部交点后按奇偶规则统计弦长；
- 阴影射线偏移参数（默认 0.001 m）沿太阳方向偏移，用于背面日照的二值遮挡判定及无透射回退分支；SVF 射线偏移（默认 0.01 m）沿面元法向偏移，用于视角因子射线；
- 组件温度与效率逐面元计算（因各面元辐照度、遮挡与背面辐照不同），系统级逆变器转换使用各面元温度的算术平均作为组串温度输入；
- 插值/回退保护：Faiman 分母下限 0.1、NOCT 热比截断 $[0.5, 2.0]$、效率修正因子非负截断、入射角余弦截断 $[-1,1]$、所有辐照度最终非负截断。

### 9.3 结果分类

模拟结果按物理类别组织为：几何结果（网格、面中心、法向、面积、倾斜角、太阳向量）、视角结果（正背面 SVF 与分解视角因子）、太阳辐射结果（日照时数、逐时与累计正背面辐照度）、组件信息结果（电池温度、有效辐照度、削峰与逆变器损失）、直流结果（逐时与累计正背面直流电量）、交流结果（逐时与累计正背面交流电量）。

---

## 10 参数汇总

### 10.1 光伏系统设置（PVSet）

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Enable Bifacial | — | — | false | 是否启用双面背面计算 |
| Grid Resolution | $r_{\text{grid}}$ | m | 0.5 | 面元网格分辨率 |
| Efficiency | $\eta_{\text{STC}}$ | — | 0.20 | STC 组件效率（毛面积基准） |
| Active Area Ratio | $\phi_{\text{active}}$ | — | 0.9 | 保留参数；因效率按毛面积定义，模型中不重复乘入 |
| Albedo | $\rho_g$ | — | 0.2 | 地面反照率 |
| Bifaciality Factor | $\phi_{\text{bi}}$ | — | 0.7 | 背面/正面效率比 |
| Row Spacing | $D$ | m | −1（自动推断） | 行间距，≤0 触发推断 |
| Module Height | $H$ | m | −1（自动推断） | 组件质心离地高度，≤0 触发推断 |
| Rear Gain Factor | $f_{\text{rg}}$ | — | 1.0 | 背面辐照经验修正因子 |
| IAM Coefficient | $b_0$ | — | 0.05 | 入射角修正系数 |
| System Loss Factor | $f_{\text{loss}}$ | — | 0.14 | 系统综合损失率 |

### 10.2 温度模型设置（TempSet）

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Enable Temperature Model | — | — | true | 是否启用电池温度与效率修正 |
| NOCT | — | °C | 45 | 标称工作电池温度（截断 30–80） |
| Temp Coefficient | $\gamma_{\%}$ 或 $\gamma$ | %/°C 或 1/°C | −0.4 | 最大功率温度系数（截断 [−1, 0]） |
| Temp Coeff Is Percent | — | — | true | 系数单位是否为 %/°C |
| Wind Speed Factor | $f_w$ | — | 1.0 | 风速缩放因子（下限 0.1） |
| Mounting Type | — | — | 0（FreeStanding） | 0/1/2/3 对应 FreeStanding / RoofMounted / BuildingIntegrated / NoWindCorrection |
| NOCT Reference Efficiency | $\eta_{\text{ref}}$ | — | 0.10 | NOCT 测量参考效率（0.01–0.5） |

### 10.3 逆变器设置（InvSet）

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Enable Inverter Model | — | — | true | 是否启用 DC–AC 转换与 MPPT |
| Rated AC Power | $P_{\text{ac,rated}}$ | W | 10000 | 逆变器额定交流功率（下限 100） |
| Nominal Efficiency | $\eta_{\text{nom}}$ | — | 0.96 | 标称效率（截断 0.85–0.999） |
| MPPT Min Voltage | $V_{\min}$ | V | 200 | MPPT 最低直流电压 |
| MPPT Max Voltage | $V_{\max}$ | V | 800 | MPPT 最高直流电压（至少 $V_{\min}+10$） |
| Clipping Ratio | $r_{\text{clip}}$ | — | 1.0 | 削峰上限倍数（下限 0.5） |
| Night Tare Loss | $P_{\text{tare}}$ | W | 5 | 夜间待机损耗阈值 |
| Nominal Vmp | $V_{\text{mp}}$ | V | 35 | 单块组件 STC 最大功率点电压 |
| Temp Coeff Voltage | $\gamma_V$ | 1/°C | −0.004 | Vmp 温度系数（截断 [−0.01, 0]） |
| Nominal Voc | $V_{\text{oc}}$ | V | 42 | 单块组件 STC 开路电压 |
| Temp Coeff Voc | $\gamma_{V_{\text{oc}}}$ | 1/°C | −0.003 | Voc 温度系数（截断 [−0.01, 0]） |

### 10.4 天空模型设置（SkySet）

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Use Perez Model | — | — | false | false 采用各向同性天空 |
| Horizon Coefficient | $c_{\text{hb}}$ | — | 1.0 | 地平线增亮缩放 |
| Circumsolar Coefficient | $c_{\text{cs}}$ | — | 1.0 | 环日增亮缩放 |
| Diffuse Ratio Threshold | $\eta_{\text{dd}}$ | — | 0.01 | DHI/GHI 低于该值时回退各向同性（0.001–1.0） |

### 10.5 射线追踪设置（RaySet）

| 参数 | 符号 | 单位 | 默认值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| SVF Sample Count | $N$ | — | 500 | 半球采样方向数（10–10000） |
| SVF Ray Offset | $d_{\text{off}}$ | m | 0.01 | 视角因子射线沿法向偏移 |
| Shadow Ray Offset | — | m | 0.001 | 直射阴影射线偏移 |
| Max Trace Distance | $d_{\max}$ | m | 10000 | 阴影视线与视角因子射线的最大追踪距离 |

### 10.6 障碍物集相关参数（ObstacleSet）

| 参数 | 符号 | 单位 | 默认/示例值 | 说明 |
|:---|:---:|:---:|:---:|:---|
| Extinction Coefficient | $k_c$ | — | 0.5 | 冠层消光系数，用于直射与漫射 Beer-Lambert 透射 |
| Leaf Area Density | LAD | m²/m³ | — | 叶面积密度，与 $k_c$ 共同决定透射 |
| Translucent Transmittance | $\tau_{\text{mat}}$ | — | 0.05 | 半透明遮阳材料透射率 |
| Tree Canopy Meshes | — | — | — | 仅用于路径长度 $s$ 与特征厚度 $l$，不参与遮挡分类 |

---

## 11 参考文献

1. ASHRAE. *ASHRAE Handbook — HVAC Applications*, Chapter 35: Solar Energy Use. American Society of Heating, Refrigerating and Air-Conditioning Engineers.
2. Campbell, G. S., & Norman, J. M. (1998). *An Introduction to Environmental Biophysics* (2nd ed.). Springer.
3. Dobos, A. P. (2012). *PVWatts Version 5 Manual*. NREL/TP-6A20-62641. National Renewable Energy Laboratory.
4. Faiman, D. (2008). Assessing the outdoor operating temperature of photovoltaic modules. *Progress in Photovoltaics: Research and Applications*, 16(4), 307–315.
5. IEC. (2009). *IEC 60891: Photovoltaic devices — Procedures for temperature and irradiance corrections to measured I–V characteristics*.
6. IEC. (2016). *IEC 61215-1: Terrestrial photovoltaic (PV) modules — Design qualification and type approval — Part 1: Test requirements*.
7. King, D. L., Boyson, W. E., & Kratochvil, J. A. (2004). *Photovoltaic Array Performance Model*. SAND2004-3535. Sandia National Laboratories.
8. Liu, B. Y. H., & Jordan, R. C. (1963). The long-term average performance of flat-plate solar-energy collectors. *Solar Energy*, 7(2), 53–74.
9. Marion, B., MacAlpine, S., Saavedra, C., et al. (2017). *A Practical Irradiance Model for Bifacial PV Modules*. NREL/TP-6A20-67847. National Renewable Energy Laboratory.
10. Perez, R., Seals, R., Ineichen, P., Stewart, R., & Menicucci, D. (1987). A new simplified version of the Perez diffuse irradiance model for tilted surfaces. *Solar Energy*, 39(3), 221–231.
11. Perez, R., Ineichen, P., Seals, R., Michalsky, J., & Stewart, R. (1990). Modeling daylight availability and irradiance components from direct and global irradiance. *Solar Energy*, 44(5), 271–289.
12. Reda, I., & Andreas, A. (2004). Solar position algorithm for solar radiation applications. *Solar Energy*, 76(5), 577–589.
13. Ross, J. (1981). *The Radiation Regime and Architecture of Plant Stands*. Dr. W. Junk Publishers.
