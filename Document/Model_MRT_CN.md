# MRT（平均辐射温度）模型

> NeosEnviSim v1.9.7.7 · 模型文档 · 本文以当前版本代码为唯一基准
> 核心实现：`Core/ThermalComfortCore/MRTmodel.cs`、`Core/ThermalComfortCore/HumanExposureModel.cs`、`Core/CommonCore/SPA.cs`、`Core/CommonCore/SolarGeometry.cs`、`Components/ThermalComfort/MeasureMrt.cs`

---

## 1. 概述

平均辐射温度（Mean Radiant Temperature, MRT）定义为：假想均匀黑体围护环境的表面温度，在该环境中人体与围护面之间的辐射换热量等于真实非均匀环境中的辐射换热量（ISO 7726:1998）。本模块面向**室外微气候**，在逐时气象驱动下，对任意测点计算考虑建筑、植被与半透明遮阳遮挡的 MRT，支持两种互补模型：

- **SolarCal 模型**：ASHRAE Standard 55-2017 推荐的工程模型，将人体受到的短波辐射通量与线性化长波偏差线性叠加（Arens et al. 2015）。
- **RayMan 模型**：以全 4π 球面视角因子对长波做四次方（Stefan–Boltzmann）精确合成，并可输出物理意义明确的归一化线性化分量（Matzarakis et al. 2010）。

此外，模块提供基于 ISO 7726:1998 的**黑球温度换算 MRT** 功能，用于将实测黑球温度、气温与风速转换为 MRT。

模块的数据链为：EPW 逐时气象 → NREL SPA 太阳位置 → 测点视角因子射线追踪（一次性预计算）→ 逐时 MRT（含短波/长波分解输出）。

## 2. 视角因子体系（4π 五分量分解）

### 2.1 定义与守恒

以测点为球心做全球面（4π）均匀方向采样，将空间方向划分为五个**互斥**分量：

| 分量 | 符号 | 含义 |
|:---:|:---:|:---|
| 天空视角因子 | $F_{\mathrm{sky}}$ (SVF) | 可见天空方向（未被任何障碍物阻挡， $z>0$） |
| 地面视角因子 | $F_{\mathrm{grd}}$ (GVF) | 可见地面方向（ $z<0$） |
| 不透光障碍物视角因子 | $F_{\mathrm{opq}}$ (OVF) | 被不透光物体（建筑等）遮挡的方向 |
| 树木视角因子 | $F_{\mathrm{tree}}$ (TVF) | 被树木细节网格遮挡的方向 |
| 半透明视角因子 | $F_{\mathrm{trans}}$ (TRVF) | 被半透明遮阳构件遮挡的方向 |

满足守恒关系：

$$F_{\mathrm{sky}} + F_{\mathrm{grd}} + F_{\mathrm{opq}} + F_{\mathrm{tree}} + F_{\mathrm{trans}} = 1$$

开敞天空下 $F_{\mathrm{sky}} = 0.5$（全球面归一），人体对上半球的几何份额**已隐含于该口径中**，因此漫射与地面反射项**不再附加 0.5 系数**（ASHRAE 55 App C 中的 $\tfrac12 f f_{\mathrm{svv}}$ 采用半球归一口径 $f_{\mathrm{svv}}$（开敞=1），换算关系 $F_{\mathrm{sky}}(4\pi)=f_{\mathrm{svv}}/2$，两种口径等价）。

### 2.2 方向采样与归类

- **采样**：球面经向等面积均匀采样（`GenerateSphereDirections`），每方向执行射线求交；地平线方向按 $z \geq 0$ 归入天空、 $z<0$ 归入地面，**无地平线死区**，保证五分量严格加和为 1。
- **归类优先级**：不透光 > 树木细节 > 半透明。同一方向被多类障碍物命中时归入最高优先级类别；DNI 透射率则按各类透射率连乘（见 §3.2）。
- **树冠路径长度**：对每棵树冠网格独立求交，按射线在该树冠内的出/入交点距离累加得到穿冠路径 $l$；射线起点位于冠内时从原点起算，避免多树间空气被误计入。

## 3. 短波辐射模型

### 3.1 人体短波辐照

人体接收的短波辐照由直射、漫射与地面反射组成（RayMan 与 SolarCal 共用同一分解）：

$$E_{\mathrm{sw}} = \underbrace{f_{\mathrm{DNI}} \cdot f_p(\gamma) \cdot I_{\mathrm{DN}}}_{\text{direct}} + \underbrace{I_{\mathrm{DH}}\left( F_{\mathrm{sky}} + F_{\mathrm{tree}} \tau_t + F_{\mathrm{trans}} \tau \right)}_{\text{diffuse}} + \underbrace{F_{\mathrm{grd}} \rho_g I_{\mathrm{GH}}}_{\text{ground reflection}}$$

其中 $\tau_t = \exp(-k_c \cdot \mathrm{LAD} \cdot l)$ 为树冠 Beer–Lambert 透射率， $k_c$ 为消光系数（默认 0.5）， $\mathrm{LAD}$ 为叶面积密度 [m²/m³]， $l$ 为特征穿冠厚度 [m]； $\tau$ 为半透明材料透射率。不透光方向对漫射无贡献。

**太阳投影系数**（站立人体，太阳高度角 $\gamma$）：

$$f_p(\gamma) = 0.308 \cos\gamma \left( 0.998 - \frac{\gamma^2}{50000} \right), \quad \gamma \in [0^\circ, 90^\circ]$$

### 3.2 DNI 暴露因子

直接法向辐照经射线逐类透射：

$$f_{\mathrm{DNI}} = \prod_{\text{hit } i} \tau_i, \quad \tau_i = \begin{cases} 0 & \text{opaque (incl. PV array)} \\ \exp(-k_c \cdot \mathrm{LAD} \cdot l_i) & \text{tree canopy} \\ \tau & \text{translucent} \end{cases}$$

多障碍物串行命中时透射率连乘；无 ObsSet 输入时 $f_{\mathrm{DNI}}=1$。

## 4. SolarCal 模型（ASHRAE 55）

短波引起的 MRT 增量（Arens et al. 2015, Eq. 6-7 的等价形式；姿态效率因子 $f$ 在 ERF 与 $\Delta T$ 推导中相消，因此对数值无影响）：

$$\Delta T_{\mathrm{sw}} = \frac{E_{\mathrm{sw}} \cdot (\alpha/\varepsilon)}{f \cdot h_r}$$

其中 $\alpha$ 为人体短波吸收率（默认 0.7）， $\varepsilon$ 为人体长波发射率（默认 0.95）， $h_r$ 为辐射换热系数 [W/(m²·K)]， $f$ 为姿态效率因子（站立 0.725 / 坐姿 0.696）。

长波增量按五类表面线性叠加（ $T^4$ 在 $T_a$ 处一阶展开，线性化系数 $c_{\mathrm{lw}}=1$）：

$$\Delta T_{\mathrm{lw}} = c_{\mathrm{lw}} \sum_{i} F_i \left( T_i - T_a \right), \quad i \in \{\mathrm{sky}, \mathrm{grd}, \mathrm{opq}, \mathrm{tree}, \mathrm{trans}\}$$

最终：

$$T_{\mathrm{MRT}} = T_a + \Delta T_{\mathrm{sw}} + \Delta T_{\mathrm{lw}}$$

## 5. RayMan 模型

长波辐射按 Stefan–Boltzmann 定律做**四次方精确合成**：

$$T_{\mathrm{MRT}}^4 = \sum_i F_i T_{\mathrm{eff},i}^4 + \frac{\alpha}{\varepsilon} \frac{E_{\mathrm{sw}}}{\sigma}$$

其中各分量的**等效黑体温度** $T_{\mathrm{eff},i}$：

- 天空：由实测下行长波辐照 $I_{\mathrm{IR}}$ 反演 $T_{\mathrm{sky}} = (I_{\mathrm{IR}}/\sigma)^{0.25}$（EPW 水平红外为实测值，发射率效应已含于测量中，**不再除以天空发射率**），钳位于 [200, 340] K；缺测时按晴空估计 $T_a - 15$ K 回退。
- 表面类（地面/不透光/树冠/半透明）： $\varepsilon \sigma T^4 = \sigma T_{\mathrm{eff}}^4 \Rightarrow T_{\mathrm{eff}} = \varepsilon^{1/4} (T + 273.15)$。

为输出物理意义明确的分量诊断，线性化分量 $dT_i = F_i (T_{\mathrm{eff},i} - T_a)$ 再按系数 $s$ 归一化，使其合计严格等于仅长波精确解：

$$s = \frac{\left( \sum_i F_i T_{\mathrm{eff},i}^4 \right)^{1/4} - 273.15 - T_a}{\sum_i F_i (T_{\mathrm{eff},i} - T_a)}, \qquad \Delta T_{\mathrm{lw},i} = s \cdot F_i (T_{\mathrm{eff},i} - T_a)$$

短波分量作为残差 $\Delta T_{\mathrm{sw}} = T_{\mathrm{MRT}} - T_a - \Delta T_{\mathrm{lw}}$，仅包含短波非线性项与总 MRT 钳位修正，不再混入夜间长波非线性残差。

## 6. 黑球温度换算 MRT（ISO 7726:1998）

黑球温度计平衡温度同时受辐射与对流影响，由黑球温度 $T_g$、气温 $T_a$、风速 $v$ 反演 MRT：

$$T_{\mathrm{MRT}}^4 = (T_g + 273.15)^4 + \frac{h_{\mathrm{cg}}}{\varepsilon_g \sigma} (T_g - T_a)$$

对流换热系数 $h_{\mathrm{cg}}$ [W/(m²·K)] 按风速阈值 $v_{\mathrm{th}}$（默认 0.3 m/s）分 regimes：

$$h_{\mathrm{cg}} = \begin{cases} 1.4 \left( \dfrac{|T_g - T_a|}{D} \right)^{0.25} & v < v_{\mathrm{th}} \quad \text{(natural convection, B.3)} \\[8pt] 6.3 \dfrac{v^{0.6}}{D^{0.4}} & v \geq v_{\mathrm{th}} \quad \text{(forced convection, B.4)} \end{cases}$$

$D$ 为球体直径（标准 0.15 m）， $\varepsilon_g$ 为球面发射率（标准 0.95）。当 $T_{\mathrm{MRT}}^4 \leq 0$（物理上不可能）时判定输入超出经验式适用范围并报错。

## 7. 参数说明

| 符号 | 含义 | 单位 | 取值 / 来源 |
|:---:|:---|:---:|:---|
| $\alpha$ | 人体短波吸收率 | — | 0.7（Arens et al. 2015） |
| $\varepsilon$ | 人体长波发射率 | — | 0.95 |
| $h_r$ | 辐射换热系数 | W/(m²·K) | 默认 5.1（ASHRAE 55） |
| $f$ | 姿态效率因子 | — | 0.725（站立）/ 0.696（坐姿） |
| $\rho_g$ | 地面短波反射率 | — | 默认 0.2，可配置 |
| $c_{\mathrm{lw}}$ | 长波线性化系数 | — | 1.0（ $T^4$ 一阶展开精确值） |
| $k_c$ | 树冠消光系数 | — | 0.5（Beer–Lambert，统一口径） |
| LAD | 叶面积密度 | m²/m³ | 默认 1.0，可配置 |
| $\tau$ | 半透明透射率 | — | 默认 0.05，可配置 |
| $\sigma$ | Stefan–Boltzmann 常数 | W/(m²·K⁴) | 5.67×10⁻⁸ |
| $\varepsilon_g$ | 黑球发射率 | — | 0.95（ISO 7726） |
| $D$ | 黑球直径 | m | 0.15（ISO 7726） |
| $v_{\mathrm{th}}$ | 对流分 regime 风速阈值 | m/s | 0.3 |

## 8. 数值实现与数据链

1. **预处理**：对每个测点进行一次 4π 射线追踪，得到五分量视角因子与 DNI 暴露因子；树冠特征厚度在逐时循环外一次计算（`canopyThicknessOverride`）。
2. **逐时循环**：EPW 逐时气象（气温、DNI、DHI、GHI、下行红外）→ NREL SPA 太阳位置（VSOP87 周期项，B、C 为弧度；经 J2000 与 2003-10-17 两个历元锚点验证）→ 按所选模型计算 MRT 与长短波分解 → 输出逐时序列与逐点空间分布。
3. **输入清洗**：DNI/DHI/GHI 非负清洗；IR 缺测回退；天空温度钳位 [200, 340] K；MRT 输出钳位 [−60, 90] °C。
4. **性能**：视角因子与采样数（`NExp`、`SVF_N`）可调；逐点计算相互独立，天然并行。

## 9. 适用性与局限

- SolarCal 适用于工程快速评估；RayMan 适用于需要精确长波各向异性的研究场景。两模型共用同一遮挡与视角因子体系，结果口径一致。
- 模型假定均匀空气温度场；表面温度未提供时回退为气温（可用于保守估计，但在强日照/夜间辐射冷却场景下会低估偏差）。
- 树木遮挡依赖树冠细节网格与简化冠体配套输入；仅提供细节网格时树冠对直射/漫射的衰减近似为不遮挡（属输入使用约定）。
- EPW 仅支持逐时记录（8760/8784，RecordsPerHour=1），为设计约束。

## 10. 参考文献

1. ASHRAE Standard 55-2017. *Thermal Environmental Conditions for Human Occupancy*. ASHRAE.
2. Arens, E., Hoyt, T., Zhou, X., Huang, L., Zhang, H., Schiavon, S. (2015). Modeling the comfort effects of short-wave solar radiation indoors. *Building and Environment*, 88, 3–9.
3. Matzarakis, A., Rutz, F., Mayer, H. (2010). Modelling radiation fluxes in simple and complex environments: basics of the RayMan model. *International Journal of Biometeorology*, 54, 131–139.
4. ISO 7726:1998. *Ergonomics of the thermal environment — Instruments for measuring physical quantities*.
5. Thorsson, S., Lindberg, F., Eliasson, I., Holmer, B. (2007). Different methods for estimating the mean radiant temperature in an outdoor urban setting. *International Journal of Climatology*, 27, 1983–1993.
6. Reda, I., Andreas, A. (2004/2008). *Solar Position Algorithm for Solar Radiation Applications*. NREL Report TP-560-34302.
7. Kubaha, K., Fiala, D., Toftum, J., Taki, A.H. (2004). Human projected area factors for detailed direct and diffuse solar radiation analysis. *International Journal of Biometeorology*, 49, 113–129.
