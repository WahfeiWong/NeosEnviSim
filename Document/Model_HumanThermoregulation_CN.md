# 人体热调节与等效温度（UTCI-Fiala 多节点模型）

> NeosEnviSim v1.9.7.7 · 模型文档 · 本文以当前版本代码为唯一基准
> 核心实现：`Core/ThermalComfortCore/FialaModel.cs`、`Core/ThermalComfortCore/FialaEqT.cs`、`Components/ThermalComfort/HumanThermoregulationSimulator.cs`

---

## 1. 概述与设计目标

本模块实现 **UTCI-Fiala 多节点人体热调节模型**（Fiala et al. 1999; 2001; 2012），并在此基础上计算一种**模拟式等效温度**（EqT, UTCI-like）。与标准 UTCI 的六阶多项式不同，EqT 直接由完整动态 Fiala 模型逐工况模拟求得，因此能够反映：

- **暴露时长**：结果随暴露时间 $D$ 变化（默认 120 min，对应 UTCI 标准的 30/120 min 双时刻采样）；
- **人体状态**：代谢率、步行速度、服装热阻、姿势、年龄、性别等个体输入完整参与动态模拟。

EqT 遵循 Bröde et al. (2012) 的等效温度定义：**使参考环境与实际环境产生相同生理响应指数的参考空气温度**。参考环境为： $T_{\mathrm{mrt}} = T_a$、10 m 高风速 $v = 0.5$ m/s、相对湿度 50%（ $T_a > 29$ °C 时水汽压封顶 20 hPa）、参考人以 1.1 m/s 步行、代谢 $M = 2.3$ met（135 W/m²）、穿着自适应服装（Havenith et al. 2012）。

模型同时输出动态热感觉 **DTS**（Fiala et al. 2012）。

## 2. 人体构造（被动系统）

### 2.1 体段与组织层

人体由 10 个球体或圆柱体段组成（左右肢体合并为单一圆柱，与 Fiala 1999 Table 2 一致）：头（半球）、面（210° 扇区圆柱）、颈、肩（130° 扇区）、胸、腹、双臂、双手、双腿、双足。每个体段由同心环状组织层构成，采用七种组织材料：脑、肺、骨、肌肉、内脏、脂肪、皮肤。皮肤按 Weinbaum et al. (1984) 分为**内层皮肤**（约 1 mm，含血液灌注与代谢产热，模拟皮肤丛）与**外层皮肤**（无灌注、无代谢，含汗腺并作为水分扩散的蒸汽屏障）。

整体数据复现平均人体：体重 73.4 kg、体表面积约 1.85 m²、体脂率 14%、基础代谢 87.1 W、心输出量 4.9 L/min、基础皮肤血流 0.4 L/min、基础皮肤湿润度 6%。各体段组织层外半径与节点数取自 Fiala 1999 Table 2（如头部：脑 r = 8.60 cm（5 节点）、骨 r = 10.05（2）、脂肪 r = 10.20（2）、皮肤 r = 10.40（4））。

### 2.2 组织热物理与生理参数

| 组织 | $k$ [W/(m·K)] | $\rho$ [kg/m³] | $c$ [J/(kg·K)] | $w_{bl,0}$ [L·s⁻¹·m⁻³] | $q_{m,0}$ [W/m³] |
|:---|:---:|:---:|:---:|:---:|:---:|
| 脑 | 0.49 | 1080 | 3850 | 10.132 | 13400 |
| 肺 | 0.28 | 550 | 3718 | CO（心输出量） | 600 |
| 骨（头/面） | 1.16 | 1500 | 1591 | 0 | 0 |
| 骨 | 0.75 | 1357 | 1700 | 0 | 0 |
| 肌肉 | 0.42 | 1085 | 3768 | 0.538 | 684 |
| 内脏 | 0.53 | 1000 | 3697 | 4.31 | 4100 |
| 脂肪 | 0.16 | 850 | 2300 | 0.0036 | 58 |
| 皮肤 | 0.47 | 1085 | 3680 | 体段相关¹ | 368 |

¹ 体段皮肤基础灌注率 [L·s⁻¹·m⁻³]：头 5.48、面 11.17、颈 6.80、肩 1.01、胸 1.58、腹 1.44、臂 1.10、手 4.54、腿 1.05、足 1.50。血液： $\rho_{bl} = 1069$ kg/m³， $c_{bl} = 3650$ J/(kg·K)。

### 2.3 生物热方程与数值格式

每个组织节点服从 Pennes (1948) 生物热方程（极/球坐标）：

$$\rho c \frac{\partial T}{\partial t} = k \left( \frac{\partial^2 T}{\partial r^2} + \frac{\omega}{r} \frac{\partial T}{\partial r} \right) + \rho_{bl} c_{bl} w_{bl} (T_{bla} - T) + q_m$$

其中 $\omega = 1$（圆柱）/ 2（球）， $T_{bla}$ 为动脉血温。离散采用**控制体积有限体积法**（节点位于组织层外半径，控制体界面取相邻节点半径中点，材料界面按串联热阻调和），时间推进为 **Crank–Nicholson**（ $\theta = 0.5$， $\Delta t > 120$ s 时退化为全隐式），血液灌注项与边界条件取隐式，每个体段形成三对角方程组并以 Thomas 算法（TDMA）求解。体段之间通过中央血池耦合，每步迭代 2 次（主动系统 → 血液循环 → 边界条件 → 求解）。

## 3. 代谢产热

节点代谢率为基础值与增量之和：

$$q_m = q_{m,bas,0} + \Delta q_{m,bas} + q_{m,sh} + q_{m,w}$$

- **局部自主调节（van't Hoff Q₁₀ 效应）**： $\Delta q_{m,bas} = q_{m,bas,0}\left[2^{(T - T_0)/10} - 1\right]$， $T_0$ 为该节点的中性态设定温度（见 §8）。
- **寒战产热**： $q_{m,sh} = a_{sh,i} \cdot \mathrm{SH} / V_{msc,i}$，仅作用于肌肉层， $a_{sh}$ 为分配系数。
- **运动产热**： $q_{m,w} = c_{w,i} \cdot H / V_{msc,i}$， $c_w$ 为工作负荷分配系数（站姿/坐姿两套，Fiala 1999/2012）。内部工作负荷：

$$H = \mathrm{act} \cdot \frac{M_{bas,0}}{\mathrm{act}_{bas}} (1 - \eta) - M_{bas,0}, \qquad \eta = \begin{cases} 0 & \mathrm{act} < 1.6 \text{ met} \\ 0.2 \tanh(0.39\,\mathrm{act} - 0.60) & \mathrm{act} \geq 1.6 \text{ met} \end{cases}$$

其中 $M_{bas,0} = 87.1$ W， $\mathrm{act}_{bas} = 0.8$ met（静卧）， $\eta$ 为人体机械效率（Wyndham 回归）。

## 4. 血液循环与逆流换热

血液系统由中央血池、逆流换热器（CCX）与组织灌注路径组成。体段静脉血温为灌注加权组织温度：

$$T_{blv} = \frac{\sum_r \beta_r V_r T_r}{\sum_r \beta_r V_r}, \qquad \beta_r = \rho_{bl} c_{bl} w_{bl,r}$$

逆流换热系数 $h_x$（W/K，Fiala 1999 Table 2：肩 0.8、臂 4.13、手 0.57、腿 6.90、足 3.40，中央体段为 0）下，体段动脉血温为：

$$T_{bla} = \frac{\rho_{bl} c_{bl} \int w_{bl}\,dV \cdot T_{blp} + h_x \cdot T_{blv}}{\rho_{bl} c_{bl} \int w_{bl}\,dV + h_x}$$

中央血池温度按全体段静脉回流（经 CCX 回温后）的灌注加权平均更新，并施加松弛因子 $\alpha_{blp}$（默认 0.85）。非中性或运动状态下，非皮肤组织灌注率随局部代谢按增益系数 $\mu_{bl} = 0.932$ K⁻¹（Stolwijk 1971）增加： $\beta = \beta_0 + \mu_{bl} \Delta q_m$。

## 5. 主动调节系统

调节系统以敏感度加权平均皮温 $T_{sk,m}$、下丘脑温度 $T_{hy}$ 及皮温变化率（负向项，K/min）为输入信号，由非线性控制方程（Fiala et al. 2001; 2012）给出四个整体效应量：

$$\begin{aligned}
\mathrm{SH} &= 10\left[\tanh(0.48\,\Delta T_{sk,m} + 3.62) - 1\right]\Delta T_{sk,m} - 27.9\,\Delta T_{hy} + 1.7\,\Delta T_{sk,m}\,\dot{T}_{sk,m}^{(-)} - 28.6 \\
\mathrm{CS} &= 35\left[\tanh(0.34\,\Delta T_{sk,m} + 1.07) - 1\right]\Delta T_{sk,m} + 3.9\,\Delta T_{sk,m}\,\dot{T}_{sk,m}^{(-)} \\
\mathrm{DL} &= 21\left[\tanh(0.79\,\Delta T_{sk,m} - 0.70) + 1\right]\Delta T_{sk,m} + 32\left[\tanh(3.29\,\Delta T_{hy} - 1.46) + 1\right]\Delta T_{hy} \\
\mathrm{SW} &= \left[0.8\tanh(0.59\,\Delta T_{sk,m} - 0.19) + 1.2\right]\Delta T_{sk,m} + \left[5.7\tanh(1.98\,\Delta T_{hy} - 1.03) + 6.3\right]\Delta T_{hy}
\end{aligned}$$

约束：SH ∈ [0, 350] W 且经运动产热补偿（ $\mathrm{SH} \leftarrow \max(0, \mathrm{SH} - H)$）；CS ∈ [0, 600]；SW ∈ [0, 23] g/min；老年人（>65 岁）对 SH 与 SW 施加衰减因子（默认 0.75）。

**局部分布**（分配系数 $a_{sw}, a_{dl}, a_{cs}, a_{sh}$ 见 Fiala 2012 Table 4，合计各为 1）：

- 体段皮肤血流： $\beta_i = \dfrac{\beta_{0,i} + a_{dl,i}\,\mathrm{DL}}{1 + a_{cs,i}\,\mathrm{CS}\, e^{-\mathrm{DL}/80}} \times 2^{(T_{sk,i} - T_{sk,i,0})/10}$ [W/K]
- 局部汗率： $\dot{m}_{sw,i} = a_{sw,i}\,\mathrm{SW} \times 2^{(T_{sk,i} - T_{sk,i,0})/10}$ [g/min]
- 局部寒战/运动产热见 §3。

## 6. 与环境的热交换

### 6.1 对流与辐射

局部对流换热系数按 Wang (1990) 实验关联式（自然/强制混合对流）：

$$h_{c,mix} = \sqrt{a_{nat}\sqrt{|T_{bs} - T_a|} + a_{frc} v_{ar} + a_{mix}}$$

系数 $a_{nat}, a_{frc}, a_{mix}$ 按体段取值（Fiala 1999/2012 Table 3）。长波辐射以有效辐射面积视角因子 $\psi_i$（站姿/坐姿）按 Stefan-Boltzmann 定律的因式分解形式计算：

$$q_R = \sigma \varepsilon_{bs} \psi_i \left( T_{bs,K}^{2} + T_{env,K}^{2} \right) \left( T_{bs,K} + T_{env,K} \right) (T_{bs} - T_{env})$$

其中 $T_{bs,K} = T_{bs} + 273.15$、 $T_{env,K} = T_{env} + 273.15$ 为绝对温度（K）。该式与 $\sigma \varepsilon_{bs} \psi_i \left( T_{bs,K}^{4} - T_{env,K}^{4} \right)$ 恒等，将四次方差分解为温差 $(T_{bs} - T_{env})$ 与辐射换热因子，便于与对流项合并为线性化的干换热形式。

体段干换热经服装串联热阻合成：

$$U_{cl}^* = \frac{1}{R_{cl} + \dfrac{1}{f_{cl}(h_{c,mix} + h_R)}}, \qquad q_{dry} = U_{cl}^* (T_{bs} - T_{env}), \quad T_{env} = \frac{h_c T_a + h_R T_{mrt}}{h_c + h_R}$$

### 6.2 风速廓线

输入风速按 1.5 m 行人高度给出，先换算为 10 m 气象风速（UTCI 口径），再按 Oke (1987) 对数廓线（粗糙度 $z_0 = 0.01$ m）折算到各体段中心高度： $v_a = v_{10}\,\ln(Z/z_0)/\ln(10/z_0)$。相对风速 $v_{ar} = \sqrt{v_w^2 + v_a^2}$（步行方向各向平均近似）。

### 6.3 皮肤蒸发与汗液蓄积

皮肤蒸发模型保证各体段表面的水-热平衡（Fiala et al. 2012, Eq. 9）：

$$\frac{p_{sk} - p_a}{R_{e,cl}} = \lambda_{H_2O} \frac{d m_{sw}}{A_{sk}\,dt} + \frac{p_{osk,sat} - p_{sk}}{R_{e,osk}}$$

外层皮肤透湿率 $1/R_{e,osk} = 0.003$ W/(m²·Pa)（ISO 7730），对应基础皮肤湿润度 6%；总蒸发阻力 $R_{e,cl}$ 为服装湿阻加边界空气层湿阻 $0.06/h_c$（Havenith et al. 2012, Eq. 22-23）。当解出的皮表水汽压 $p_{sk}$ 超过饱和值 $p_{sk,sat}$ 时钳位于饱和值，未蒸发汗液在表面积蓄（上限 35 g/m²，超出即滴落，Jones & Ogawa 1992）。皮肤湿润度 $w = E_{evap}/E_{max}$。

### 6.4 呼吸散热

采用 Fanger (1973) 形式（显热 + 潜热，随肺通气量即整体代谢 $\int q_m dV$ 变化）：

$$E_{rsp} = 3.233 \int q_m\,dV \left( 0.0277 - 6.5 \times 10^{-5} T_a - 4.91 \times 10^{-6} p_a \right)$$
$$C_{rsp} = 1.44 \times 10^{-3} \int q_m\,dV \left( 32.6 - 0.934\, T_a + 1.96 \times 10^{-4} p_a \right)$$

总呼吸散热分配于呼吸道体段：肺 50%、面 25%、颈 25%。

## 7. 服装模型

- **实际环境**：用户给定整体服装热阻 $I_{cl}$ [clo]，均匀分配于各体段（面部裸露）， $f_{cl} = 1 + 1.81 I_{cl}$；服装湿阻 $R_{e,cl} = 0.06 I_{cl}/i_m$（ $i_m = 0.38$）。
- **参考环境**：自适应服装模型（Havenith et al. 2012），局部 $I_{cl}$ 为气温的指数函数（头/躯干/下臂/手/上腿/下腿/足七类），极寒下向专用防寒服过渡。
- **风与行走修正**：总热阻修正 $\mathrm{CORR}\,I_T = \exp[-0.0512(v_{ar} - 0.4) + 0.794 \times 10^{-3}(v_{ar} - 0.4)^2 - 0.0639 v_w]$，空气层热阻 $I_{a,r} = 0.0853(0.92 e^{-0.15 v_{ar} - 0.22 v_w} - 0.0045)$，并回算为 $I_{cl}$ 修正因子；湿阻修正 $\mathrm{CORR}\,R_{eT} = \exp[-0.468(v_{ar} - 0.15) + 0.080(v_{ar} - 0.15)^2 - 0.874 v_w + 0.358 v_w^2]$（ISO 9920 / ISO 11079 体系）。

## 8. 中性态自校准（调节设定点）

调节系统的全部设定点（ $T_{sk,m,set}$、 $T_{hy,set}$、各组织节点 $T_0$、局部皮肤 $T_{sk,i,0}$、血池温度）通过一次内部**热中性稳态模拟**获得：裸体、静卧 0.8 met、 $T_a = T_{sr} = 30$ °C、 $v = 0.05$ m/s、rh = 40%、基础血流与基础代谢（Fiala 1999 Table 3）。由此保证中性态下调节响应严格为零（定义一致性），并与文献值（ $T_{sk,m} = 34.3$ °C、 $T_{hy} = 37.0$ °C、 $T_{re} = 36.9$ °C）对照自检（偏差 > 0.7 K 时给出提示）。

## 9. 动态热感觉（DTS）

$$DTS = 3 \tanh\left[ a\,\Delta T_{sk,m} + g + \frac{0.11\,\dot{T}_{sk,m}^{(-)} + 1.91\, e^{-0.681 t}\, \dot{T}_{sk,m,\max}^{(+)}}{1 + g} \right]$$

$$g = 7.94 \exp\left( \frac{-0.902}{\Delta T_{hy} + 0.4} + \frac{7.612}{\Delta T_{sk,m} - 4} \right)$$

其中 $a = 0.30$ K⁻¹（ $\Delta T_{sk,m} < 0$）/ $1.08$ K⁻¹（ $\Delta T_{sk,m} > 0$）； $\dot{T}_{sk,m}^{(-)}$ 为负向皮温变化率（K/min）； $\dot{T}_{sk,m,\max}^{(+)}$ 为正向速率峰值，自出现时刻起按 $e^{-0.681t}$ 衰减（ $t$ 以 min 计）；分母极点已做防护。

## 10. 等效温度（EqT）求解

遵循 Bröde et al. (2012) 的操作化流程：

1. **实际环境模拟**：以用户个体与环境运行 $D$ 分钟动态模拟，于 $t_1 = 0.25D$ 与 $t_2 = D$ 采样 7 项生理应变指标：直肠温度（腹内脏核心）、平均皮肤温度（敏感度加权）、面部皮肤温度、皮肤血流（占基础值 %）、汗率 [g/min]、皮肤湿润度 [%]、寒战 [W]。
2. **响应指数**：14 个变量（7 指标 × 2 时刻）经主成分分析第一主成分线性组合：

$$\mathrm{RI} = \sum_i sc_i \frac{x_i - AM_i}{SD_i}$$

各 $AM$、 $SD$、 $sc$ 取自 Bröde et al. (2012) Table 2（如直肠温度 30/120 min：AM = 36.99/37.43 °C，SD = 0.39/1.15，sc = 0.097/0.101）。
3. **参考曲线**：对参考环境在 $T_a \in [-50, 70]$ °C（0.5 K 网格）预计算响应指数曲线（按暴露时长与步长缓存，单调化处理），对实际响应指数反插值得到 EqT。

由此，EqT 在参考工况下恒等于气温（定义自洽），并随暴露时长、代谢、服装、个体参数连续变化。

## 11. 数值实现与数据链

- 求解流程：中性态自校准（一次性）→ 参考曲线（按 $D$、 $\Delta t$ 缓存）→ 逐工况实际模拟 + 响应指数 + EqT + DTS。
- 步长默认 $\Delta t = 60$ s（Crank–Nicholson + 每步 2 次外迭代）；建议在极端热湿工况下以 30/15 s 验证收敛。
- 输入链：HTE 结构化环境（气温、MRT、RH/水汽压、1.5 m 风速）→ 本模块（内部换算 10 m 风口径）→ 逐时 EqT/DTS/皮温/核心温度/汗率/寒战输出。
- 解剖固定为 Fiala 参考人（73.4 kg）；体重/身高输入当前不改变解剖（文档化说明）。

## 12. 适用性与局限

- 模型经广泛验证（5–50 °C、0.8–9 met；局部/平均皮温典型偏差 ±1 K、核心温度 ±0.3 K、寒战/出汗 ±30 W、感觉 ±1 级，Fiala et al. 2012; Psikuta et al. 2012）。
- 未包含体适能、热适应/习服对调节的影响（UTCI-Fiala 原模型的既定边界）；心输出量在运动下不升高（肺灌注恒为基础值）。
- 呼吸散热采用 Fanger 简化式（与 UTCI-Fiala 一致）；扩散透湿为单层近似。
- EqT 为**自定义等效温度**，与标准 UTCI 多项式在定义域内趋势一致，但数值不等价，不应混用称谓。

## 13. 参考文献

1. Fiala, D. (1998). *Dynamic Simulation of Human Heat Transfer and Thermal Comfort*. PhD Thesis, De Montfort University.
2. Fiala, D., Lomas, K.J., Stohrer, M. (1999). A computer model of human thermoregulation for a wide range of environmental conditions: the passive system. *Journal of Applied Physiology*, 87, 1957–1972.
3. Fiala, D., Lomas, K.J., Stohrer, M. (2001). Computer prediction of human thermoregulatory and temperature responses to a wide range of environmental conditions. *International Journal of Biometeorology*, 45, 143–159.
4. Fiala, D., Havenith, G., Bröde, P., Kampmann, B., Jendritzky, G. (2012). UTCI-Fiala multi-node model of human heat transfer and temperature regulation. *International Journal of Biometeorology*, 56, 429–441.
5. Havenith, G., Fiala, D., Błażejczyk, K., Richards, M., Bröde, P., Holmér, I., Rintamäki, H., Benshabat, Y., Jendritzky, G. (2012). The UTCI-Clothing model. *International Journal of Biometeorology*, 56, 461–470.
6. Bröde, P., Fiala, D., Błażejczyk, K., Holmér, I., Jendritzky, G., Kampmann, B., Tinz, B., Havenith, G. (2012). Deriving the operational procedure for the Universal Thermal Climate Index (UTCI). *International Journal of Biometeorology*, 56, 481–494.
7. Psikuta, A., Fiala, D., Laschewski, G., Jendritzky, G., Richards, M., Błażejczyk, K., Mekjavič, I., Rintamäki, H., de Dear, R., Havenith, G. (2012). Validation of the Fiala multi-node thermophysiological model for UTCI application. *International Journal of Biometeorology*, 56, 443–460.
8. Fiala, D., Lomas, K.J., Stohrer, M. (2003). First principles modelling of thermal sensation responses in steady-state and transient conditions. *ASHRAE Transactions*, 109(1), 179–186.
9. Pennes, H.H. (1948). Analysis of tissue and arterial blood temperatures in the resting human forearm. *Journal of Applied Physiology*, 1, 93–122.
10. Wang, X.-L. (1990). Convective heat losses from segments of the human body. *Climate and Buildings*, 3, 8–14.
11. Stolwijk, J.A.J. (1971). *A mathematical model of physiological temperature regulation in man*. NASA CR-1855.
12. Jones, B.W., Ogawa, Y. (1992). Transient interaction between the human and the thermal environment. *ASHRAE Transactions*, 98, 189–196.
