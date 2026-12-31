# PST（生理主观温度）模块模型文档

## 1 概述与指标定义

PST（Physiological Subjective Temperature，生理主观温度）是一种基于人体热平衡的室外热环境评价指标，源自 Błażejczyk 提出的 MENEX 系列人—环境热交换模型，当前实现对应其 MENEX_2005 版本（Błażejczyk, 2005）。与 PMV、PET、UTCI 等指标类似，PST 将气象要素（空气温度、湿度、风速、平均辐射温度）与人体要素（代谢、服装、活动状态）耦合到一个完整的人体热平衡框架中，但其输出采用"主观等效温度"形式：先求人体与环境之间的净热蓄存，再将该蓄存量反演为以温度表示的主观热感觉。

MENEX_2005 采用**两阶段（two-step）稳态求解**刻画人体从接触环境到产生体温调节适应的过程：

- **第一阶段（初始稳态）**：以经验公式给出的初始平均皮肤温度 $T_s$ 计算各热流分量，得到净体热蓄存 $S$，并由此派生主观温度指数 **STI**（Subjective Temperature Index，°C）、生理应变比 **PhS**（Physiological Strain，无量纲，定义为对流与蒸发热流之比 $C/E$）和人体热负荷 **HL**（Heat Load in man，无量纲）。STI 表征体温调节机制启动之前人体所承受的热负荷水平。
- **第二阶段（适应性稳态）**：根据第一阶段蒸发热损失的大小对皮肤温度进行蒸发冷却修正，得到适应后皮肤温度 $T_{sR}$，并以服装微气候内的"内部平均辐射温度" iMRT 为参考重新闭合一次热平衡，得到适应后净热蓄存 $S_R$，最终输出 **PST**（°C）与适应后平均皮肤温度 **SkinTemp**（ $T_{sR}$，°C）。PST 表征人体在环境中停留约 15–20 min、生理适应基本完成后的主观热感觉，是本模块的核心输出指标。

四个输出指标的分工为：**PST/STI** 是以温度为量纲的热感觉标度（适应后/适应前）；**PhS** 指示体温调节的方向（散热依赖蒸发还是对流）与强度；**HL** 指示体温调节中枢为维持热平衡所承受的相对负荷。冷/热应激分级阈值见第 5 节。

---

## 2 人体热平衡方程

### 2.1 热平衡方程与符号约定

模型以单位体表面积（W/m²）为基准，将人体简化为"核心—皮肤—服装"三层稳态系统，热平衡方程写为：

$$M + Q + C + E + \text{Res} = S$$

各项均为相对于人体的热流密度，**符号约定为：得热为正、失热为负**。其中：

- $M$：代谢产热率（W/m²），恒为正；
- $Q$：辐射收支（W/m²）， $Q = R + L$，由短波（太阳）辐射吸收 $R$ 与净长波辐射 $L$ 组成；
- $C$：对流换热（W/m²），空气温度低于皮肤温度时为负（失热）；
- $E$：蒸发散热（W/m²），含汗液蒸发与皮肤不感蒸发，散热时为负；
- $\text{Res}$：呼吸热损失（W/m²），含呼吸显热与潜热；
- $S$：净体热蓄存（W/m²）。 $S<0$ 表示人体处于失热（冷应激）状态， $S>0$ 表示蓄热（热应激）状态， $S=0$ 为热平衡。

代谢产热 $M$ 可由步行速度按 ISO 8996 简化关系自动估计：

$$M = 58 + 70 \cdot v'$$

其中 $v'$ 为人体相对空气的移动速度（m/s）。 $v'=0$ 对应静息代谢 58 W/m²， $v'=1.1$ m/s（约 4 km/h 步行）对应 135 W/m²；自动计算结果被限制在 $[58,\ 400]$ W/m² 区间内。当用户直接指定 $M$ 时，模型对 $M$ 与 $v'$ 的一致性进行检查：若 $|M-(58+70\,v')|>30$ W/m² 则给出提示，但不中断计算。

### 2.2 初始平均皮肤温度

第一阶段的平均皮肤温度由 Błażejczyk 经验回归式给出：

$$T_s = 26.4 + 0.02138 \cdot \text{MRT} + 0.2095 \cdot t - 0.0185 \cdot f - 0.009 \cdot v_a + 0.6 \cdot (I_{cl} - 1) + 0.00128 \cdot M$$

其中 MRT 为平均辐射温度（°C）， $t$ 为空气温度（°C）， $f$ 为相对湿度（%）， $v_a$ 为风速（m/s）， $I_{cl}$ 为服装热阻（clo）， $M$ 为代谢率（W/m²）。计算结果被约束在生理合理区间 $[22.0,\ 37.5]$ °C 内。

### 2.3 各热流分量的构成式

**辐射收支。** 模型将环境长波分为地面与大气两部分，与人体长波发射合并为净长波辐射：

$$L_g = \varepsilon_s \, \sigma \, (273 + T_g)^4$$

$$L_a = \varepsilon_s \, \sigma \, (273 + t)^4 \left(0.82 - 0.25 \cdot 10^{-0.094\, e}\right)$$

$$L_s = \varepsilon_h \, \sigma \, (273 + T_s)^4$$

$$L = \left(0.5\,L_g + 0.5\,L_a - L_s\right) \cdot I_{rc}$$

其中 $T_g$ 为地表温度（°C）， $e$ 为实际水汽压（hPa）， $\varepsilon_s=0.97$ 为自然表面发射率， $\varepsilon_h=0.95$ 为人体发射率， $\sigma = 5.667\times10^{-8}$ W/(m²·K⁴) 为 Stefan-Boltzmann 常数， $I_{rc}$ 为服装对换热的缩减系数（见第 3 节）。地面与大气长波各取 0.5 权重，近似人体竖直姿态下半球角系数的均分。

**太阳辐射吸收。** 模型不显式分解直接/散射辐射分量，而是以平均辐射温度 MRT 为媒介反演人体所吸收的全部短波辐射：

$$R = \left[\varepsilon_h\,\sigma\,(273+\text{MRT})^4 - \varepsilon_s\,\sigma\,(273+t)^4\right] \cdot I_{rc}$$

因此 MRT 是短波辐射进入热平衡的唯一通道，须由外部辐射模拟（如黑球温度计法、RayMan 或本插件的 MRT 模块）提供，并应已综合直接辐射、天空散射、地面反射及周边表面长波的作用。

**对流换热：**

$$C = h_c \cdot (t - T_s) \cdot I_{rc}$$

**蒸发散热：**

$$E = h_e \cdot (e - e_s) \cdot w \cdot I_e - \left[0.42\cdot(M - 58) - 5.04\right]$$

其中 $h_e$ 为蒸发换热系数， $e_s$ 为皮肤温度下的饱和水汽压， $w$ 为皮肤湿润度， $I_e$ 为服装对蒸发的缩减系数（均见第 4 节）；方括号项 $0.42(M-58)-5.04$ 为随活动强度增长的汗液分泌潜热基准项。

**呼吸热损失：**

$$\text{Res} = 0.0014 \cdot M \cdot (t - 35) + 0.0173 \cdot M \cdot (0.1\,e - 5.624)$$

第一项为呼吸显热（参照 35 °C 呼气温度），第二项为呼吸潜热。

**净体热蓄存：**

$$S = M + Q + C + E + \text{Res}, \qquad Q = R + L$$

### 2.4 两阶段求解流程

第一阶段按上述各式求得 $S$ 后，直接派生 STI、PhS、HL 三个适应前指标。第二阶段考虑排汗蒸发对皮肤的冷却作用：当第一阶段蒸发热损失 $E < -50$ W/m² 时，人体已启动明显的汗液蒸发调节，皮肤温度按下式下修：

$$\Delta T_s = \begin{cases} 0.066\,(E + 50) & E < -50\ \text{W/m}^2 \\ 0 & E \geq -50\ \text{W/m}^2 \end{cases}$$

$$T_{sR} = \text{clip}\left(T_s + \Delta T_s,\ 22.0,\ 37.5\right)\ [^\circ\text{C}]$$

随后保持 $M$、 $R$、 $\text{Res}$ 不变，以 $T_{sR}$ 与服装内平均辐射温度 iMRT 重新计算长波、对流与蒸发项，得到适应后净热蓄存 $S_R$，最终求得 PST。第二阶段为**单次（single-pass）修正**，不再迭代回代。

---

## 3 服装与对流/辐射换热

### 3.1 服装热阻

服装热阻 $I_{cl}$（clo）支持两种获取方式。温度自适应方式采用 MENEX_2005 推荐的气候—着装经验式：

$$
I_{cl} = \begin{cases}
3.0 & t < -30\,^\circ\text{C} \\
1.691 - 0.0436 \cdot t & -30 \leq t \leq 25\,^\circ\text{C} \\
0.6 & t > 25\,^\circ\text{C}
\end{cases}$$

即假设行人随气温增减衣物。用户也可直接指定固定的 $I_{cl}$（如夏季典型值 0.8 clo）。无论何种方式， $I_{cl}$ 最终被限制在 $[0.1,\ 3.5]$ clo 区间内。

### 3.2 地表温度估算

地表温度 $T_g$ 用于地面长波项 $L_g$。自动估算时按云量 $N$（%）区分天空状况：

$$T_g = \begin{cases}
t & N \geq 80\ \% \\
1.25\,t & N < 80\ \%,\ t \geq 0\,^\circ\text{C} \\
0.9\,t & N < 80\ \%,\ t < 0\,^\circ\text{C}
\end{cases}$$

即阴天时地表与气温接近，晴天地表日间升温更强、夜间辐射冷却略低于气温。用户亦可直接输入实测或模拟得到的 $T_g$。

### 3.3 综合风速与换热系数

对流与蒸发的驱动力取风速与人体移动速度之和：

$$v = v_a + v', \qquad v \geq 0.1\ \text{m/s}$$

**对流—辐射综合换热系数** $h_c$ [W/(m²·K)]：

$$h_c = \left(0.013\,p - 0.04\,t - 0.503\right) \cdot v^{0.4}, \qquad h_c \geq 0.5$$

其中 $p$ 为大气压（hPa）。该式同时计入气压、气温对空气热物性的影响。

**服装热传导系数** $h_c'$ [W/(m²·K)]，表示穿过服装层的导热能力：

$$h_c' = \frac{\left(0.013\,p - 0.04\,t - 0.503\right) \cdot 0.53}{I_{cl}\,\left(1 - 0.27\,v^{0.4}\right)}, \qquad h_c' \geq 0.1$$

分母中 $1-0.27\,v^{0.4}$ 描述风对服装隔热层的穿透削减；分母设有 0.01 的下限保护。

### 3.4 服装缩减系数

**换热缩减系数** $I_{rc}$（无量纲），表示服装对显热（对流+辐射）交换的削弱程度：

$$I_{rc} = \frac{h_c'}{h_c' + h_c + 21.55\times10^{-8}\,T^3}, \qquad I_{rc} \in [0.001,\ 1.0]$$

其中 $T = 273 + t$（K）， $21.55\times10^{-8}\,T^3$ 为辐射换热线性化系数。 $I_{rc}=1$ 对应无服装（裸体），趋近 0 对应强隔热。

**蒸发缩减系数** $I_e$（无量纲）：

$$I_e = \frac{h_c'}{h_c' + h_c}, \qquad I_e \in [0.001,\ 1.0]$$

---

## 4 蒸发与湿度通道

### 4.1 蒸发换热系数

$$h_e = \frac{\left[t\left(0.00006\,t - 0.00002\,p + 0.011\right) + 0.02\,p - 0.773\right] \cdot 0.53}{I_{cl}\,\left(1 - 0.27\,v^{0.4}\right)}, \qquad h_e \geq 0.01$$

单位为 W/(m²·hPa)。与 $h_c'$ 类似，服装与风速通过同一分母项作用于蒸发换热。

### 4.2 皮肤饱和水汽压与皮肤湿润度

皮肤温度下的饱和水汽压采用指数近似式：

$$e_s = \exp\left(0.058\,T_s + 2.003\right)\ \text{[hPa]}$$

皮肤湿润度 $w$（无量纲，皮肤被汗液覆盖的面积分数）随皮肤温度分段变化：

$$
w = \begin{cases}
1.0 & T_s > 36.5\,^\circ\text{C} \\
\dfrac{1.031}{37.5 - T_s} - 0.065 & 22.0 \leq T_s \leq 36.5\,^\circ\text{C} \\
0.001 & T_s < 22.0\,^\circ\text{C}
\end{cases}
\qquad w \in [0.001,\ 1.0]$$

其物理含义是：皮肤温度越高，体温调节驱动的排汗越充分，皮肤表面越接近完全湿润。

### 4.3 湿度双通道与一致性

模型在两条路径上分别使用湿度信息：(i) 实际水汽压 $e$ 进入大气长波 $L_a$、蒸发驱动梯度 $(e-e_s)$ 与呼吸潜热；(ii) 相对湿度 $f$ 进入皮肤温度回归式（2.2 节）与第二阶段服装内水汽压 $e^*$（4.4 节）。为保证两条通道不自相矛盾，气象参数预处理执行如下规则：

- **AutoVP = true（默认）**：由空气温度与相对湿度按 Goff-Gratch 公式计算饱和水汽压 $e_s(t)$，再按 $e = e_s(t)\cdot f/100$ 得到实际水汽压；
- **AutoVP = false**：必须直接提供实际水汽压 $e$（hPa）；此时模型用同一 Goff-Gratch 饱和水汽压反算相对湿度 $f = \text{clip}(100\,e/e_s(t),\ 0,\ 100)$，使 RH 通道与 VP 通道保持一致；
- 无论采用哪种方式，相对湿度 $f$ 都必须提供且始终校验于 $[0,\ 100]$ % 区间内；计算所得水汽压若为非正值，则取 0.01 hPa 并给出警告。

Goff-Gratch 饱和水汽压公式分水面与冰面两支（ $T=273.15+t$ K， $T_{st}=373.16$ K， $e_{st}=1013.246$ hPa； $T_0=273.16$ K， $e_0=6.1071$ hPa）。

水面（ $t \geq 0$ °C）：

$$\begin{aligned}
\log_{10} e_s =\ & -7.90298\left(\frac{T_{st}}{T}-1\right) + 5.02808\log_{10}\frac{T_{st}}{T} \\
& - 1.3816\times10^{-7}\left(10^{\,11.344\,(1-T/T_{st})}-1\right) \\
& + 8.1328\times10^{-3}\left(10^{\,-3.49149\,(T_{st}/T-1)}-1\right) + \log_{10} e_{st}
\end{aligned}$$

冰面（ $t < 0$ °C）：

$$\log_{10} e_s = -9.09718\left(\frac{T_0}{T}-1\right) - 3.56654\log_{10}\frac{T_0}{T} + 0.876793\left(1-\frac{T}{T_0}\right) + \log_{10} e_0$$

### 4.4 适应阶段的服装内水汽压

第二阶段中，蒸发驱动力改为服装微气候内的水汽压 $e^*$ 与适应后皮肤饱和水汽压之差。 $e^*$ 以 Magnus 型公式由内部平均辐射温度 iMRT 与相对湿度估算：

$$e^* = 6.12 \cdot 10^{\frac{7.5\,\text{iMRT}}{237.7+\text{iMRT}}} \cdot 0.01\,f\ \text{[hPa]}$$

适应后蒸发热损失相应改写为：

$$E_R = h_e\,\sqrt{v}\,\left(e^* - e_{sR}\right)\,w_R\,I_e - \left[0.42\,(M-58) - 5.04\right]$$

其中 $e_{sR}=\exp(0.058\,T_{sR}+2.003)$， $w_R$ 按 4.2 节分段公式以 $T_{sR}$ 计算；与第一阶段相比，此式额外引入 $\sqrt{v}$ 风速因子以增强蒸发对环境的响应。

---

## 5 PST 求解与应激分级

### 5.1 由热蓄存反演主观温度

模型假设人体感受到的主观温度偏离参考温度的量与净热蓄存 $|S|^{0.75}$ 经 Stefan-Boltzmann 律折算的等效黑体温差相当。定义温度修正量：

$$\Delta\Theta(X) = \left[\frac{|X|^{0.75}}{\varepsilon_h\,\sigma} + 273^4\right]^{0.25} - 273\ [^{\circ}\mathrm{C}]$$

**STI（第一阶段）**以 MRT 为参考温度，按蓄存符号判定冷/热端：

$$\text{STI} = \begin{cases} \text{MRT} - \Delta\Theta(S) & S < 0 \\ \text{MRT} + \Delta\Theta(S) & S \geq 0 \end{cases}$$

**PST（第二阶段）**以服装内平均辐射温度 iMRT 为参考温度：

$$\text{PST} = \begin{cases} \text{iMRT} - \Delta\Theta(S_R) & S_R < 0 \\ \text{iMRT} + \Delta\Theta(S_R) & S_R \geq 0 \end{cases}$$

当 $S=0$（或 $S_R=0$）时 $\Delta\Theta=0$，PST 退化为 iMRT，即热平衡状态下主观温度等于服装内环境的等效辐射温度。求解为闭式代数反演，无需迭代。

### 5.2 内部平均辐射温度 iMRT

服装微气候内的平均辐射温度由服装空腔辐射平衡导出：

$$\text{iMRT} = \left[\frac{R + L + L_s}{\varepsilon_h\,\sigma}\right]^{0.25} - 273\ [^{\circ}\mathrm{C}]$$

其中 $L$、 $L_s$ 为第一阶段数值。该式可等价展开为：

$$\text{iMRT} = \left[\frac{R + (0.5\,L_a + 0.5\,L_g)\,I_{rc} + L_s\,(1-I_{rc})}{\varepsilon_h\,\sigma}\right]^{0.25} - 273$$

满足两条边界条件： $I_{rc}=1$（无服装）且 MRT $=t$ 时 iMRT $\to$ MRT； $I_{rc}\to 0$（理想隔热）时 iMRT $\to T_s$。

### 5.3 第二阶段的闭合

适应阶段保持 $M$、 $R$、 $\text{Res}$ 不变，依次重算：

$$L_{sR} = \varepsilon_h\,\sigma\,(273+T_{sR})^4,\qquad L_R = (0.5\,L_g+0.5\,L_a-L_{sR})\,I_{rc}$$

$$Q_R = R + L_R,\qquad C_R = h_c\,(\text{iMRT}-T_{sR})\,I_{rc}$$

$$S_R = M + Q_R + C_R + E_R + \text{Res}$$

其中 $E_R$ 见 4.4 节。

### 5.4 生理应变比 PhS

$$\text{PhS} = \frac{C}{E}$$

该比值指示体温调节的方向与强度：散热以对流失热为主（PhS 大）时环境偏冷，以汗液蒸发为主（PhS 小或为负，即对流反向得热）时环境偏热。数值保护：当 $|E| < 10^{-3}$ W/m² 时比值发散，按蒸发热损失的符号取 $\pm 1000$（ $E>0$ 取 $+1000$， $E<0$ 取 $-1000$）。分级如下：

| PhS | 生理应变等级 |
|:---:|:---|
| $<0$ | 极端热应激（Extreme hot strain） |
| $0 \sim 0.24$ | 重度热应激（Great hot strain） |
| $0.25 \sim 0.74$ | 中度热应激（Moderate hot strain） |
| $0.75 \sim 1.50$ | 热中性（轻微应变，Thermoneutral） |
| $1.51 \sim 4.00$ | 中度冷应激（Moderate cold strain） |
| $4.01 \sim 8.00$ | 重度冷应激（Great cold strain） |
| $>8.00$ | 极端冷应激（Extreme cold strain） |

### 5.5 人体热负荷 HL

HL 由第一阶段蓄存 $S$ 与蒸发热损失 $E$ 联合构造，表征体温调节中枢的相对负荷。记 $R^{+}=\max(0,\,R)$（MENEX 指数项假设太阳辐射吸收非负，夜间辐射收支为负时仅以钳制后的值进入指数，能量平衡中仍保留带符号的 $R$），并记底数 $B=\max\!\left(0,\ \dfrac{S+1000}{1000}\right)$（非负下限保护：负底数的分数幂 $5/(1+R)$、 $2-1/(1+R)$ 在 $S<-1000$ W/m² 的极端情形下会产生 NaN），则：

$$
\text{HL} = \begin{cases}
B^{\,\frac{5}{1+R^{+}}} & S<0,\ E\geq-50 \\[4pt]
B^{\,2-\frac{1}{1+R^{+}}} & S\geq0,\ E\geq-50 \\[4pt]
\dfrac{E}{-50}\cdot B^{\,\frac{5}{1+R^{+}}} & S<0,\ E<-50 \\[4pt]
\dfrac{E}{-50}\cdot B^{\,2-\frac{1}{1+R^{+}}} & S\geq0,\ E<-50
\end{cases}
$$

当蒸发散热很强（ $E<-50$ W/m²）时，HL 按 $E/(-50)$ 线性放大。分级如下：

| HL | 热负荷等级 |
|:---:|:---|
| $\leq 0.250$ | 极端冷应激 |
| $0.251 \sim 0.820$ | 重度冷应激 |
| $0.821 \sim 0.975$ | 中度冷应激 |
| $0.976 \sim 1.025$ | 热中性 |
| $1.026 \sim 1.180$ | 中度热负荷 |
| $1.181 \sim 1.750$ | 重度热负荷 |
| $\geq 1.751$ | 极端热负荷 |

### 5.6 PST 与 STI 热感觉分级

| PST（°C） | 热感觉 |
|:---:|:---|
| $<-36$ | 严寒（Frosty） |
| $-36 \sim -16.1$ | 很冷（Very cold） |
| $-16 \sim 4$ | 冷（Cold） |
| $4.1 \sim 14$ | 凉爽（Cool） |
| $14.1 \sim 24$ | 舒适（Comfortable） |
| $24.1 \sim 34$ | 温暖（Warm） |
| $34.1 \sim 44$ | 热（Hot） |
| $44.1 \sim 54$ | 很热（Very hot） |
| $>54$ | 酷热（Sweltering） |

| STI（°C） | 热感觉 |
|:---:|:---|
| $<-38$ | 极冷（Extremely cold） |
| $-38 \sim -20.1$ | 很冷（Very cold） |
| $-20 \sim -0.5$ | 冷（Cold） |
| $-0.4 \sim 22.5$ | 凉爽（Cool） |
| $22.6 \sim 31.9$ | 舒适（Comfortable） |
| $32 \sim 45.9$ | 温暖（Warm） |
| $46 \sim 54.9$ | 热（Hot） |
| $55 \sim 69.9$ | 很热（Very hot） |
| $\geq 70$ | 酷热（Sweltering） |

---

## 6 参数说明

### 6.1 气象参数

| 符号 | 含义 | 单位 | 取值 / 来源 |
|:---:|:---|:---:|:---|
| $t$ | 空气干球温度 | °C | 实测或气象数据；默认 26 |
| $v_a$ | 风速（**1.1 m 高度**） | m/s | 实测或按高度换算；默认 0.5 |
| $f$ | 相对湿度 | % | 恒为必需输入，校验 $[0,100]$；默认 50 |
| $e$ | 实际水汽压 | hPa | AutoVP=true 时由 Goff-Gratch 公式与 $f$ 计算；AutoVP=false 时直接输入并反算 $f$ |
| $p$ | 大气压 | hPa | 默认 1013.25（ $\leq0$ 时回退标准大气压） |
| MRT | 平均辐射温度 | °C | 外部辐射模拟提供（黑球法、RayMan 或 MRT 模块）；默认 30 |
| $N$ | 云量 | % | $[0,100]$；仅用于 $T_g$ 自动估算；默认 0 |
| $T_g$ | 地表温度 | °C | 自动估算（云量修正）或直接输入；默认随气温 |

### 6.2 人体参数

| 符号 | 含义 | 单位 | 取值 / 来源 |
|:---:|:---|:---:|:---|
| $M$ | 代谢产热率 | W/m² | 自动方式 $M=58+70\,v'$（ISO 8996，限幅 $[58,400]$）或直接输入（ $\geq58$）；默认 135 |
| $v'$ | 人体移动速度 | m/s | 默认 1.1（约 4 km/h 步行）；范围 0–3 |
| $I_{cl}$ | 服装热阻 | clo | 温度自适应公式或直接输入；限幅 $[0.1,3.5]$；默认 0.8（手动） |
| Alb | 服装表面太阳反照率 | % | **MENEX_2005 预留字段，不参与计算**；模型通过 MRT 整体计入短波辐射，故反照率的影响应由外部 MRT 模拟体现；默认 30，范围 0–100 |

### 6.3 物理常数与内部变量约束

| 符号 | 含义 | 数值 / 约束 |
|:---:|:---|:---|
| $\sigma$ | Stefan-Boltzmann 常数 | $5.667\times10^{-8}$ W/(m²·K⁴) |
| $\varepsilon_s$ | 自然表面发射率 | 0.97 |
| $\varepsilon_h$ | 人体表面发射率 | 0.95 |
| $T_s,\ T_{sR}$ | 平均皮肤温度 | 限幅 $[22.0,\ 37.5]$ °C |
| $w,\ w_R$ | 皮肤湿润度 | 限幅 $[0.001,\ 1.0]$ |
| $I_{rc},\ I_e$ | 服装换热 / 蒸发缩减系数 | 限幅 $[0.001,\ 1.0]$ |
| $h_c$ | 对流—辐射综合换热系数 | $\geq 0.5$ W/(m²·K) |
| $h_c'$ | 服装热传导系数 | $\geq 0.1$ W/(m²·K) |
| $h_e$ | 蒸发换热系数 | $\geq 0.01$ W/(m²·hPa) |

---

## 7 数值实现与数据链

**数据流。** 计算以结构化数据传递：气象参数经水汽压/地表温度预处理后打包为气象数据集，人体参数经代谢率/服装预处理后打包为人体参数集，二者共同进入核心求解器执行第 2–5 节的两阶段算法，输出 PST、STI、PhS（数值与等级文本）、HL 与适应后皮肤温度 $T_{sR}$。

**风速高度口径。** 本模块的风速输入定义为 **1.1 m 高度（人体重心高度）风速**。数据链中其他模块的口径可能不同：UTCI 计算通常以气象标准的 10 m 风速为输入并在内部折减至 1.1 m；部分人—环境换热（HTE）模块采用 1.5 m 高度风速。向 PST 模块提供风速前，应确认已完成相应的高度换算（如对数律/指数律风廓线），避免不同高度口径混用造成的系统性偏差。

**湿度通道。** 预处理保证 RH 与 VP 两条湿度通道一致（见 4.3 节）：AutoVP=true 时由 RH 计算 VP，AutoVP=false 时由 VP 反算 RH，二者不会相互矛盾；RH 始终经 $[0,100]$ % 校验。

**数值保护。** 实现中对所有可能奇异的位置设置下限：综合风速 $v\geq0.1$ m/s； $h_c'$、 $h_e$ 分母 $\geq0.01$；HL 底数 $B\geq0$、指数输入 $R^{+}\geq0$；PhS 在 $|E|<10^{-3}$ 时取符号化极值 $\pm1000$。皮肤温度、湿润度、缩减系数等生理量均限幅于生理/物理合理区间（见 6.3 节）。

**适用范围监控。** 当适应后净热蓄存 $|S_R|>200$ W/m² 时，模型判定环境条件可能超出 MENEX_2005 的标定范围并给出警告，提示改用 UTCI、PET 等更适合极端条件的指标，或检查 MRT 输入的合理性。

---

## 8 局限性

1. **稳态假设**：模型为双稳态（初始+适应）近似，不含瞬态热惯性与时变边界；对于快速变化的天气或间歇性活动，其结果应理解为等效稳态描述。
2. **单次适应修正**：第二阶段对皮肤温度仅做一次蒸发冷却修正，不迭代收敛；在强蒸发条件下可能低估适应的深度。
3. **MRT 依赖外部供给**：短波辐射不经模型内部分解，全部经由 MRT 进入热平衡；MRT 的质量（含反照率、遮挡、表面温度的处理）直接决定 PST 在强日照条件下的可靠性。服装反照率参数为预留字段，不参与本模型计算。
4. **经验回归式**：初始皮肤温度 $T_s$、湿润度 $w$、着装气候自适应式等均来自特定人群与气候条件下的回归，外推到极端冷/热、高湿或特殊人群（儿童、老人）时精度下降； $|S_R|>200$ W/m² 即视为超出适用范围。
5. **风速口径**：风速按 1.1 m 高度定义，直接使用其他高度（10 m、1.5 m）的观测值将引入偏差，须先行换算。
6. **均匀着装与姿态假设**：模型假设全身均匀着装、竖直站立姿态（地面/大气长波各半权重），不适用于局部着装差异显著或躺卧等情形。

---

## 9 参考文献

1. Błażejczyk, K. (2005). MENEX_2005 — the updated version of man-environment heat exchange model. *Proceedings of the 11th International Conference on Environmental Ergonomics*, Ystad, Sweden, 222–225.
2. Błażejczyk, K., & Matzarakis, A. (2007). Assessment of bioclimatic differentiation of Poland based on the human heat balance. *Geographia Polonica*, 80(1), 63–82.
3. Błażejczyk, K., Epstein, Y., Jendritzky, G., Staiger, H., & Tinz, B. (2012). Comparison of UTCI to selected thermal indices. *International Journal of Biometeorology*, 56, 515–535.
4. Fanger, P. O. (1970). *Thermal Comfort: Analysis and Applications in Environmental Engineering*. McGraw-Hill, New York.
5. ISO 7730 (2005). *Ergonomics of the thermal environment — Analytical determination and interpretation of thermal comfort using calculation of the PMV and PPD indices and local thermal comfort criteria*. International Organization for Standardization, Geneva.
6. ISO 9920 (2007). *Ergonomics of the thermal environment — Estimation of thermal insulation and water vapour resistance of a clothing ensemble*. International Organization for Standardization, Geneva.
7. ISO 8996 (2004). *Ergonomics of the thermal environment — Determination of metabolic rate*. International Organization for Standardization, Geneva.
8. VDI 3787, Blatt 2 (2008). *Environmental meteorology — Methods for the human biometeorological evaluation of climate and air quality for urban and regional planning at regional level — Part I: Climate*. Beuth Verlag, Berlin.
9. Goff, J. A., & Gratch, S. (1946). Low-pressure properties of water from −160 to 212 F. *Transactions of the American Society of Heating and Ventilating Engineers*, 52, 95–122.
10. WMO (1988). *General meteorological standards and recommended practices*, Appendix A, WMO Technical Regulations, WMO-No. 49. World Meteorological Organization, Geneva.
