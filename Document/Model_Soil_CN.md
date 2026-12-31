# 土壤热物理模块：模型方法文档

## 1. 概述与适用范围

本模块模拟裸土及均匀下垫面的地表温度与地表能量平衡，为微气候与建筑环境模拟提供下边界热通量与地表温度边界条件。模型由三个耦合的子模型构成：

| 子模型 | 方法 | 关键参考文献 |
|---|---|---|
| 土壤温度动态 | Force-Restore 双层方案 | Deardorff (1978)；Noilhan & Planton (1989) |
| 地表潜热（蒸散） | Penman–Monteith 单源模型 / 简化 $\beta$ 法 | Allen et al. (1998, FAO-56)；Noilhan & Planton (1989)；Kondo & Saigusa (1994) |
| 近地层湍流输送 | 中性对数风廓线 + 总体理查森数稳定度修正 | Louis (1979) |

模型的状态变量为表层温度 $T_1$ 与深层温度 $T_2$，分别以日周期（ $\tau_1 = 24\ \mathrm{h}$）和更长周期（ $\tau_2$，表征年尺度深层热惯性）为特征时间尺度。每个时间步内，模型联立求解地表能量平衡方程

$$R_n = H + LE + G$$

并通过不动点迭代保证该式严格闭合。模型输入为 EPW 逐时气象记录（干球温度、相对湿度、大气压力、水平面总辐射、大气长波辐射、风速等），输出为逐时的 $T_1$、 $T_2$、 $R_n$、 $H$、 $LE$、 $G$、湿度可用性因子 $\beta$、空气动力学阻力 $r_a$、土壤表面阻力 $r_s$ 以及蒸散发 $ET$。

适用范围：

- 裸土、稀疏低植被以及均匀人工铺装（沥青、混凝土）下垫面；
- 逐时及亚时（子步）时间尺度，模拟时长自数日至全年；
- 作为单层地表方案与微气候、建筑能耗、室外热舒适等模型耦合的下边界模块。

---

## 2. 物理模型

### 2.1 地表能量平衡

$$R_n = H + LE + G$$

符号约定： $R_n$ 向下（指向地表）为正； $H$ 与 $LE$ 向上（离开地表）为正； $G$ 向下（进入土壤）为正。模型在每一子步通过迭代使该式严格成立；当潜热达到物理上限被截断时，超额能量按固定比例再分配（见 §2.5.6），从而在任何工况下都保持能量闭合。

| 通量 | 符号 | 单位 | 含义 |
|---|---|---|---|
| 净辐射 | $R_n$ | $\mathrm{W/m^2}$ | 短波与长波净辐射之和 |
| 感热通量 | $H$ | $\mathrm{W/m^2}$ | 地表与大气的湍流显热交换 |
| 潜热通量 | $LE$ | $\mathrm{W/m^2}$ | 地表蒸散耗能 |
| 地热通量 | $G$ | $\mathrm{W/m^2}$ | 传入土壤的热通量（能量平衡余项） |

### 2.2 净短波辐射

$$R_{n,sw} = (1 - \alpha_s)\,K^{\downarrow}, \qquad K^{\downarrow} = \frac{GHI}{\Delta t_h}$$

EPW 水平面总辐射 $GHI$ 为前一小时累积量（ $\mathrm{Wh/m^2}$），除以步长小时数 $\Delta t_h$ 后得到该步内的平均辐照度 $K^{\downarrow}$（ $\mathrm{W/m^2}$）。 $\alpha_s$ 为地表短波反照率。

### 2.3 净长波辐射

$$R_{n,lw} = \varepsilon_s\left(L^{\downarrow} - \sigma T_{g,\mathrm{K}}^{4}\right)$$

$$R_n = R_{n,sw} + R_{n,lw}$$

式中 $L^{\downarrow}$ 为大气下行长波辐射（取自 EPW 水平红外辐射字段， $\mathrm{W/m^2}$）， $T_{g,\mathrm{K}} = T_g + 273.15$ 为地表绝对温度， $\sigma = 5.67\times10^{-8}\ \mathrm{W/(m^2\,K^4)}$。模型将地表视为灰体，长波吸收率等于发射率 $\varepsilon_s$。

### 2.4 感热通量

$$H = \rho_a c_p\,\frac{T_g - T_a}{r_a}$$

式中 $\rho_a c_p$ 为空气定压体积热容（ $\rho_a$ 由理想气体定律给出， $c_p = 1004\ \mathrm{J/(kg\,K)}$）， $T_g$ 即状态变量 $T_1$， $T_a$ 为空气温度， $r_a$ 为空气动力学阻力（§2.7）。

### 2.5 潜热通量与蒸发模型链

模型提供三种潜热计算方法：Penman–Monteith 单源模型（推荐）、简化 $\beta$ 法、无潜热。三者共用同一套湿度可用性因子 $\beta$ 与能量再分配机制。

#### 2.5.1 Penman–Monteith 单源模型

对裸土或均匀下垫面，单源 Penman–Monteith 方程为

$$LE = \frac{\Delta\,(R_n - G) + \rho_a c_p\,D_g\,/\,r_a}{\Delta + \gamma\,(1 + r_s / r_a)}$$

式中 $\Delta$ 为饱和水汽压曲线在地表温度处的斜率， $\gamma$ 为干湿表常数， $r_s$ 为土壤表面阻力， $D_g$ 为以地表温度定义的水汽压亏缺：

$$D_g = \max\big(0,\ e_s(T_g) - e_a\big)$$

由于 $G = R_n - H - LE$， $G$ 同时出现在方程两端，故可用能项 $(R_n - G)$ 与地表能量平衡迭代耦合求解（见 §4.3）。

#### 2.5.2 简化 $\beta$ 法

$$LE = \beta\,\frac{\rho_a c_p}{\gamma}\,\frac{D_g}{\max(r_a,\ 10\ \mathrm{s/m})}$$

式中 $\beta$ 由统一的湿度参数化方案给出（§2.5.4），即简化法与 Penman–Monteith 法受同一组土壤湿度设置驱动；分母对 $r_a$ 设下限 $10\ \mathrm{s/m}$ 以避免强不稳定条件下的奇异。

#### 2.5.3 无潜热

$$LE = 0, \qquad \beta = 0, \qquad r_s = 0$$

用于完全干燥表面或敏感性分析。

#### 2.5.4 湿度可用性因子 $\beta$

$$\beta = \mathrm{clip}\big(\beta^{*},\ \beta_{\min},\ 1\big)$$

$\beta^{*}$ 由所选方法给出：

**（a）ISBA / Noilhan 方案**

$$\beta^{*} = \frac{w_g}{w_{sat}}$$

**（b）直接指定**

$$\beta^{*} = \beta_{\mathrm{user}}$$

**（c）Kondo–Saigusa 参数化**

定义归一化湿度 $r = w_g / w_{sat}$ 与 S 形函数 $S(x) = \big[1 + e^{-b\,(x - a)}\big]^{-1}$，则

$$\beta^{*} = \frac{S(r) - S(0)}{S(1) - S(0)}$$

该式将原始 S 形曲线两端归一：干土（ $r = 0$）时 $\beta^{*} = 0$，饱和（ $r = 1$）时 $\beta^{*} = 1$。阈值参数 $a$ 与陡度参数 $b$ 依土壤质地索引取值（见 §3.3）。

**（d）幂律**

$$\beta^{*} = \left(\frac{w_g}{w_{sat}}\right)^{n_\beta}$$

当启用强制湿润表面（`ForceWetSurface`）时，优先取 $\beta = \mathrm{clip}(\beta_{\mathrm{wet}},\ \beta_{\min},\ 1)$，用于模拟降雨或灌溉后的短时湿润状态。

#### 2.5.5 土壤表面阻力 $r_s$

采用 ISBA 形式的指数参数化：

$$r_s = \min\Big(r_{s,\max},\ r_{s,\min}\exp\big[a_s\,(1 - \beta)\big]\Big)$$

边界行为： $\beta \geq 1$（饱和）时 $r_s = r_{s,\min}$； $\beta \leq 0.01$（干燥）时 $r_s = r_{s,\max}$。 $r_s$ 亦可由用户直接指定，此时跳过该参数化。

#### 2.5.6 潜热上限与能量再分配

潜热通量受物理上限 $LE_{\max}$ 约束：

$$LE_c = \min\big(LE_{\max},\ \max(0,\ LE)\big), \qquad \Delta LE = LE - LE_c$$

当截断产生的超额能量 $\Delta LE > 1\ \mathrm{W/m^2}$ 时，其 40% 分配给感热，其余部分经能量平衡残差进入地热通量：

$$H \leftarrow H + 0.4\,\Delta LE, \qquad G \leftarrow R_n - H - LE_c$$

该机制对全部潜热方法一致适用，保证任何工况下 $R_n = H + LE + G$ 严格闭合。

### 2.6 Force-Restore 土壤温度方程

表层（日周期层）与深层温度分别满足

$$\frac{dT_1}{dt} = \frac{2}{\rho C\, d_1}\,G - \frac{2\pi}{\tau_1}\,(T_1 - T_2)$$

$$\frac{dT_2}{dt} = \frac{1}{\rho C\, d_2}\,G + \frac{2\pi}{\tau_2}\,(T_1 - T_2)$$

其中恢复项系数 $2\pi/\tau_1$、 $2\pi/\tau_2$ 分别对应日周期与深层慢变周期的松弛。时间常数取

$$\tau_1 = 86400\ \mathrm{s}\ (24\ \mathrm{h}), \qquad \tau_2 = \mathrm{clip}\Big(\tau_1\,\frac{d_2}{0.5\ \mathrm{m}},\ \tau_1,\ 10\,\tau_1\Big)$$

$\rho C$ 为土壤容积热容，由土类预设给出（§3.1）； $d_1$、 $d_2$ 分别为表层与深层厚度。

### 2.7 近地层阻力与稳定度修正

EPW 风速为 10 m 参考高度值，经中性对数风廓线折算到测量高度 $z$：

$$u(z) = u_{10}\,\frac{\ln(z / z_{0m})}{\ln(10 / z_{0m})}$$

当 $z \leq 1.5\,z_{0m}$ 或 $z_{0m} \geq 10\ \mathrm{m}$ 时不作折算，直接取 $u(z) = u_{10}$；风速下限为 $0.1\ \mathrm{m/s}$。

中性条件下的空气动力学阻力为

$$r_a = \frac{\ln(z / z_{0m})\,\ln(z / z_{0h})}{\kappa^{2}\,u(z)}, \qquad r_a \in [r_{a,\min},\ r_{a,\max}]$$

可选的稳定度修正以总体理查森数为稳定度参数：

$$Ri = \frac{g\,(T_g - T_a)\,z}{(T_a + 273.15)\,u^{2}(z)}$$

按 Louis (1979) 参数化修正阻力：

$$f_{\mathrm{stab}} = \begin{cases}
\big(1 + c\sqrt{-Ri}\big)^{-1}, & Ri < 0 \quad \text{(unstable)} \\[6pt]
1 + d\,Ri, & Ri > 0 \quad \text{(stable)} \\[6pt]
1, & Ri = 0 \quad \text{(neutral)}
\end{cases}
\qquad r_a \leftarrow r_a\,f_{\mathrm{stab}}$$

$r_a$ 亦可由用户直接指定，此时跳过廓线计算与稳定度修正，仅作界限裁剪。

### 2.8 水汽压与热力学辅助关系

饱和水汽压采用 Tetens (1930) 公式，全模型统一以 kPa 计：

$$e_s(T) = 0.6108\,\exp\!\Big(\frac{17.27\,T}{T + 237.3}\Big) \quad [\mathrm{kPa}]$$

饱和水汽压曲线斜率：

$$\Delta(T) = \frac{4098\,e_s(T)}{(T + 237.3)^{2}} \quad [\mathrm{kPa/^{\circ}C}]$$

实际水汽压与地表水汽压亏缺：

$$e_a = e_s(T_a)\,\frac{RH}{100}, \qquad D_g = \max\big(0,\ e_s(T_g) - e_a\big)$$

干湿表常数与空气密度（气压 $P$ 以 kPa 计，模型内部统一为 kPa 单位制）：

$$\gamma = 0.665\times10^{-3}\,P \quad [\mathrm{kPa/^{\circ}C}], \qquad \rho_a = \frac{P \times 1000}{R_d\,(T_a + 273.15)} \quad [\mathrm{kg/m^3}]$$

温度相关的汽化潜热：

$$\lambda(T) = 2.501\times10^{6} - 2361\,T \quad [\mathrm{J/kg}]$$

蒸散发换算与参考蒸散发（FAO-56 草地参考面， $r_a^{\mathrm{ref}} = 208/u$、 $r_s^{\mathrm{ref}} = 70\ \mathrm{s/m}$）：

$$ET = \frac{LE}{\lambda(T_a)}\times 3600 \quad [\mathrm{mm/h}], \qquad ET_{\mathrm{ref}} = \frac{1}{\lambda(T_a)}\,\frac{\Delta\,(R_n - G) + \rho_a c_p\,D_a\,/\,r_a^{\mathrm{ref}}}{\Delta + \gamma\,(1 + r_s^{\mathrm{ref}} / r_a^{\mathrm{ref}})}\times 3600 \quad [\mathrm{mm/h}]$$

其中 $D_a = \max(0,\ e_s(T_a) - e_a)$， $\Delta$ 取空气温度处的斜率。

---

## 3. 参数说明

### 3.1 土壤热物性参数（`SoilThermalConfig`）

参数应用顺序：先按土类调用预设写入整套热物性，随后用户显式输入的容积热容、反照率与发射率覆盖对应预设值；模型内部不再二次重置，保证用户输入始终生效。

| 符号 | 代码字段 | 含义 | 单位 | 默认 / 来源 |
|---|---|---|---|---|
| $\lambda_s$ | `ThermalConductivity` | 土壤导热系数 | $\mathrm{W/(m\,K)}$ | 土类预设 |
| $\rho C$ | `VolumetricHeatCapacity` | 容积热容 | $\mathrm{MJ/(m^3\,K)}$（内部 $\times10^{6}$ 换算为 $\mathrm{J/(m^3\,K)}$） | 土类预设 |
| $\alpha_d$ | `ThermalDiffusivity` | 热扩散率 | $\mathrm{m^2/s}$ | 土类预设 |
| $\alpha_s$ | `SurfaceAlbedo` | 地表短波反照率 | -- | 土类预设，用户可覆盖 |
| $\varepsilon_s$ | `SurfaceEmissivity` | 地表长波发射率 | -- | 0.95 |
| $d_1$ | `TopLayerDepth` | 表层厚度 | $\mathrm{m}$ | 0.05 |
| $d_2$ | `DeepLayerDepth` | 深层厚度 | $\mathrm{m}$ | 0.5 |
| $LE_{\max}$ | `MaxLatentHeatFlux` | 潜热通量物理上限 | $\mathrm{W/m^2}$ | 1000 |
| $N_{\mathrm{sub}}$ | `SubStepsPerHour` | 每小时子步数 | -- | 10 |
| $\mathrm{tol}$ | `EnergyBalanceTolerance` | 能量平衡迭代收敛容差 | $\mathrm{W/m^2}$ | 0.1 |
| -- | `MaxIterations` | 单个子步的最大迭代次数 | -- | 20 |
| $T_1(0)$ | `InitialSurfaceTemperature` | 表层温度初值 | $^{\circ}\mathrm{C}$ | 缺省取首小时气温 |
| $T_2(0)$ | `InitialDeepTemperature` | 深层温度初值 | $^{\circ}\mathrm{C}$ | 缺省取年均温或首小时气温 |

土类热物性预设（典型值，参考 Campbell (1985) 及工程传热文献）：

| 土类 | $\lambda_s$ [W/(m·K)] | $\rho C$ [MJ/(m³·K)] | $\alpha_d$ [m²/s] | $\alpha_s$ | $\varepsilon_s$ |
|---|:---:|:---:|:---:|:---:|:---:|
| 干砂 | 0.3 | 1.3 | $0.23\times10^{-6}$ | 0.25 | 0.95 |
| 湿砂 | 2.5 | 2.5 | $1.00\times10^{-6}$ | 0.20 | 0.95 |
| 干黏土 | 0.5 | 1.4 | $0.36\times10^{-6}$ | 0.20 | 0.95 |
| 湿黏土 | 2.0 | 2.8 | $0.71\times10^{-6}$ | 0.15 | 0.95 |
| 沥青混凝土 | 1.25 | 2.15 | $0.58\times10^{-6}$ | 0.15 | 0.95 |

注：Force-Restore 时间积分中直接参与的物性为 $\rho C$、 $d_1$、 $d_2$； $\lambda_s$ 与 $\alpha_d$ 作为土类参考属性保留。

### 3.2 表层空气动力学参数（`SoilSurfaceConfig`）

| 符号 | 代码字段 | 含义 | 单位 | 默认 |
|---|---|---|---|---|
| $z$ | `WindMeasurementHeight` | 风速测量高度 | $\mathrm{m}$ | 2.0 |
| $z_{0m}$ | `MomentumRoughnessLength` | 动量粗糙度 | $\mathrm{m}$ | 0.001 |
| $z_{0h}$ | `ScalarRoughnessLength` | 热量/水汽标量粗糙度 | $\mathrm{m}$ | $10^{-4}$ |
| $\kappa$ | `KarmanConstant` | 冯·卡门常数 | -- | 0.41 |
| $r_a$ | `AerodynamicResistance` | 用户直接指定的阻力（ $>0$ 时生效） | $\mathrm{s/m}$ | $-1$（不生效） |
| -- | `UseStabilityCorrection` | 启用稳定度修正 | -- | false |
| $c,\ d$ | `StabilityC` / `StabilityD` | Louis 修正系数 | -- | 5.0 / 5.0 |
| $r_{a,\min}$ | `MinAerodynamicResistance` | 阻力下限 | $\mathrm{s/m}$ | 10 |
| $r_{a,\max}$ | `MaxAerodynamicResistance` | 阻力上限 | $\mathrm{s/m}$ | 500 |

### 3.3 土壤湿度参数（`SoilMoistureConfig`）

| 符号 | 代码字段 | 含义 | 单位 | 默认 |
|---|---|---|---|---|
| -- | `BetaMethod` | $\beta$ 方案选择 | -- | Noilhan |
| $w_g$ | `SurfaceSoilMoisture` | 表层体积含水率 | $\mathrm{m^3/m^3}$ | 0.25 |
| $w_{sat}$ | `FieldCapacity` | 饱和/田间持水量 | $\mathrm{m^3/m^3}$ | 0.35 |
| $\beta_{\mathrm{user}}$ | `DirectBeta` | 直接指定的 $\beta$ | -- | 0.5 |
| -- | `SoilTextureIndex` | 质地索引（1=砂土 … 5=黏土） | -- | 3 |
| $n_\beta$ | `BetaExponent` | 幂律指数 | -- | 1.0 |
| $\beta_{\min}$ | `BetaMin` | $\beta$ 下限 | -- | 0.05 |
| $r_{s,\min}$ | `MinSoilResistance` | 湿润土壤表面阻力 | $\mathrm{s/m}$ | 50 |
| $r_{s,\max}$ | `MaxSoilResistance` | 干燥土壤表面阻力 | $\mathrm{s/m}$ | 500 |
| $a_s$ | `BetaSensitivityIndex` | 阻力对 $\beta$ 的敏感指数 | -- | 5.0 |
| $r_s$ | `SoilSurfaceResistance` | 用户直接指定的土壤阻力（ $>0$ 时生效） | $\mathrm{s/m}$ | $-1$（不生效） |
| -- | `ForceWetSurface` / `ForcedWetBeta` | 强制湿润表面及其 $\beta$ | -- | false / 1.0 |

Kondo–Saigusa 方案的质地参数：

| 质地索引 | 土壤类型 | $a$（阈值） | $b$（陡度） |
|:---:|:---:|:---:|:---:|
| 1 | 砂土 | 0.10 | 4.0 |
| 2 | 壤质砂土 | 0.15 | 3.5 |
| 3 | 壤土 | 0.20 | 3.0 |
| 4 | 粉砂壤土 | 0.25 | 2.5 |
| 5 | 黏土 | 0.30 | 2.0 |

---

## 4. 数值实现

### 4.1 时间离散与子步

每个 EPW 时间步（ $\Delta t_h$ 小时）等分为 $N_{\mathrm{sub}} = 10$ 个子步，子步长 $\Delta t = 3600\,\Delta t_h / N_{\mathrm{sub}}$ 秒。子步划分使表层热惯性 $\rho C\,d_1$ 与小时尺度强迫的时间尺度相匹配，抑制显式积分的数值振荡。

### 4.2 表层温度迭代

每个子步内对 $T_1$ 作不动点迭代：以当前猜测值 $T_1^{\mathrm{guess}}$ 计算地表通量组（§2），按 Force-Restore 方程推进得到 $T_1^{\mathrm{new}}$。收敛判据以热通量残差表示：

$$\mathrm{Res} = \big|T_1^{\mathrm{new}} - T_1^{\mathrm{guess}}\big|\,\frac{\rho C\, d_1}{\Delta t} \;<\; \max\big(\mathrm{tol},\ 10^{-6}\big) \quad [\mathrm{W/m^2}]$$

未收敛时按松弛因子 0.5 更新猜测值： $T_1^{\mathrm{guess}} \leftarrow 0.5\,(T_1^{\mathrm{guess}} + T_1^{\mathrm{new}})$；单个子步最多迭代 20 次。该松弛有效阻尼长波辐射 $\sigma T_g^4$ 反馈引起的振荡。

### 4.3 Penman–Monteith 与地热通量的耦合迭代

选用 Penman–Monteith 方法时， $LE$ 依赖于 $G$（可用能 $R_n - G$），而 $G$ 又是能量平衡余项，二者在子步内嵌套迭代：以前一子步的 $G$ 为初值，迭代

$$G^{\mathrm{new}} = R_n - H - LE^{(k)}, \qquad G^{(k+1)} = 0.5\,\big(G^{(k)} + G^{\mathrm{new}}\big)$$

当 $|G^{\mathrm{new}} - G^{(k)}| < 1\ \mathrm{W/m^2}$ 时收敛，最多迭代 5 次。

### 4.4 深层温度更新与输出平均

子步内 $T_1$ 收敛后，深层温度按下式显式推进：

$$T_2 \leftarrow T_2 + \Delta t\,\Big[\frac{G}{\rho C\, d_2} + \frac{2\pi}{\tau_2}\,(T_1 - T_2)\Big]$$

逐子步收敛后的通量（ $R_n$、 $H$、 $LE$、 $G$、 $\beta$、 $r_a$、 $r_s$）累加并除以 $N_{\mathrm{sub}}$，得到对应整个 EPW 时间步的平均输出。

### 4.5 初始化

$$T_1(0) = T_{1,0}; \qquad T_2(0) = T_{2,0}$$

其中 $T_{1,0}$ 可由用户直接指定，缺省取首小时气温； $T_{2,0}$ 可由用户直接指定，缺省取年平均气温，再缺省取首小时气温。

### 4.6 稳定性与界限

- 风速下限 $0.1\ \mathrm{m/s}$， $r_a$ 裁剪至 $[10,\ 500]\ \mathrm{s/m}$， $r_s$ 裁剪至 $[r_{s,\min},\ r_{s,\max}]$；
- $\beta$ 裁剪至 $[\beta_{\min},\ 1]$； $LE$ 非负且不超过 $LE_{\max}$；
- $\tau_2$ 裁剪至 $[\tau_1,\ 10\tau_1]$； $d_1$、 $d_2$ 下限 $10^{-3}\ \mathrm{m}$；
- 收敛容差下限 $10^{-6}\ \mathrm{W/m^2}$，防止病态容差。

---

## 5. 输入数据链与预处理

### 5.1 数据链概览

EPW 逐时气象 → 预处理（单位换算、缺失回退、覆盖输入）→ 近地层阻力与稳定度 → 地表能量平衡迭代 → $T_1$ / $T_2$ 推进 → 输出 $G$、地表温度、感热/潜热、蒸散发。

### 5.2 EPW 气象输入

模型读取 EPW 逐时记录中的：干球温度、相对湿度、大气压力、水平面总辐射（GHI）、水平红外辐射（下行长波）、风速。其中 GHI 与水平红外辐射为小时累积量（ $\mathrm{Wh/m^2}$），按 $\Delta t_h$ 折算为平均辐照度（ $\mathrm{W/m^2}$）；气压小于 $10\ \mathrm{kPa}$ 视为缺失，回退取标准海平面气压 $101.325\ \mathrm{kPa}$。

### 5.3 风速高度订正

EPW 风速视为 10 m 参考高度值，经 §2.7 的中性对数廓线折算到测量高度 $z$（粗糙度 $z_{0m}$），再代入阻力公式。气象要素覆盖输入（气温、相对湿度、风速、GHI、下行长波）在预处理阶段生效，与 EPW 字段走同一计算路径；覆盖气温时建议同步覆盖相对湿度，以保持温度–湿度–水汽压之间的物理一致性。

### 5.4 模型输出

逐时输出：地表温度 $T_1$、深层温度 $T_2$、净辐射 $R_n$、感热 $H$、潜热 $LE$、地热通量 $G$（四者满足 $R_n = H + LE + G$ 闭合）、湿度可用性因子 $\beta$、空气动力学阻力 $r_a$、土壤表面阻力 $r_s$、蒸散发 $ET$ 与 FAO-56 参考蒸散发 $ET_{\mathrm{ref}}$。

---

## 6. 局限性与适用条件

1. **集总双层结构**：Force-Restore 为两层集总参数化，不能解析土壤内部的连续温度剖面；需要精细剖面或多层热传导的场合应使用一维多层土壤模型。
2. **单源假设**：Penman–Monteith 按单层均匀表面（裸土/均一铺装）处理；植被覆盖、冠层分层或复合下垫面需采用多层或多源模型。
3. **土壤湿度为外部给定**： $w_g$ 不参与土壤水收支的时间积分，降雨、灌溉与干燥过程需由外部提供时间序列或常值。
4. **长波简化**：地表按灰体处理，大气发射率的影响并入 EPW 下行长波输入；复杂几何（天空可视因子、周边表面）引起的长波重分配不在本模块内。
5. **湍流参数化**：稳定度修正为基于总体理查森数的体参数化（Louis 1979），在强稳定、极低风速或高粗糙下垫面条件下精度有限。
6. **不考虑的过程**：雪盖、冻土相变、水平平流与侧向热传导、土壤水的垂直运移均不包含。
7. **数值保护的意义**： $LE_{\max}$ 与能量再分配是数值保护机制，触发时保持能量闭合，但意味着该时步的潜热受人为上限约束，解释结果时应予以注意。

---

## 7. 参考文献

1. Deardorff, J.W. (1978). Efficient prediction of ground surface temperature and moisture, with inclusion of a layer of vegetation. *Journal of Geophysical Research*, 83(C4), 1889–1903.
2. Noilhan, J. & Planton, S. (1989). A simple parameterization of land surface processes for meteorological models. *Monthly Weather Review*, 117, 536–549.
3. Allen, R.G., Pereira, L.S., Raes, D. & Smith, M. (1998). *Crop Evapotranspiration: Guidelines for Computing Crop Water Requirements*. FAO Irrigation and Drainage Paper 56, Rome, Italy.
4. Louis, J.F. (1979). A parametric model of vertical eddy fluxes in the atmosphere. *Boundary-Layer Meteorology*, 17, 187–202.
5. Kondo, J. & Saigusa, N. (1994). Modelling the evaporation from bare soil with a formula for vaporization in the soil pores. *Journal of the Meteorological Society of Japan*, 72(3), 413–420.
6. Tetens, O. (1930). Über einige meteorologische Begriffe. *Zeitschrift für Geophysik*, 6, 297–309.
7. Campbell, G.S. (1985). *Soil Physics with BASIC: Transport Models for Soil-Plant Systems*. Elsevier, Amsterdam.
