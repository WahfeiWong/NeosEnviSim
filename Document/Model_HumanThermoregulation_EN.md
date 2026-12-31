# Human Thermoregulation and Equivalent Temperature (UTCI-Fiala Multi-Node Model)

> NeosEnviSim v1.9.7.7 · Model documentation · This document reflects the current code base only
> Core implementation: `Core/ThermalComfortCore/FialaModel.cs`, `Core/ThermalComfortCore/FialaEqT.cs`, `Components/ThermalComfort/HumanThermoregulationSimulator.cs`

---

## 1. Overview and objectives

This module implements the **UTCI-Fiala multi-node model of human thermoregulation** (Fiala et al. 1999; 2001; 2012) and computes a **simulation-based equivalent temperature** (EqT, UTCI-like) on top of it. Unlike the standard UTCI sixth-order polynomial, EqT is obtained by running the full dynamic Fiala model for each condition, so it reflects:

- **Exposure duration**: results vary with the exposure time $D$ (default 120 min, reproducing the UTCI standard 30/120 min dual sampling);
- **Individual state**: metabolic rate, walking speed, clothing insulation, posture, age and sex fully participate in the dynamic simulation.

EqT follows the equivalent-temperature definition of Bröde et al. (2012): **the air temperature of the reference environment that produces the same physiological response index as the actual environment**. The reference environment is defined by $T_{\mathrm{mrt}} = T_a$, wind speed $v = 0.5$ m/s at 10 m height, relative humidity 50% (vapour pressure capped at 20 hPa for $T_a > 29$ °C), a reference subject walking at 1.1 m/s with metabolic rate $M = 2.3$ met (135 W/m²), wearing adaptive clothing (Havenith et al. 2012).

The module additionally outputs the Dynamic Thermal Sensation **DTS** (Fiala et al. 2012).

## 2. Body construction (passive system)

### 2.1 Body elements and tissue layers

The body consists of 10 spherical or cylindrical elements (bilateral limbs merged into single cylinders, exactly per Fiala 1999 Table 2): head (hemisphere), face (cylinder, 210° sector), neck, shoulders (130° sector), thorax, abdomen, arms (both), hands (both), legs (both), feet (both). Each element is built of annular concentric tissue layers using seven tissue materials: brain, lung, bone, muscle, viscera, fat and skin. Following Weinbaum et al. (1984), the skin is split into **inner skin** (~1 mm; blood-perfused and metabolic, representing the cutaneous plexus) and **outer skin** (no perfusion, no metabolism; contains the sweat glands and acts as the vapour barrier for moisture diffusion).

The overall data replicate an average person: body weight 73.4 kg, surface area ≈1.85 m², body fat 14%, basal metabolism 87.1 W, cardiac output 4.9 L/min, basal skin blood flow 0.4 L/min and basal skin wettedness 6%. Layer outer radii and node counts follow Fiala 1999 Table 2 (e.g. head: brain r = 8.60 cm (5 nodes), bone r = 10.05 (2), fat r = 10.20 (2), skin r = 10.40 (4)).

### 2.2 Tissue thermophysical and physiological properties

| Tissue | $k$ [W/(m·K)] | $\rho$ [kg/m³] | $c$ [J/(kg·K)] | $w_{bl,0}$ [L·s⁻¹·m⁻³] | $q_{m,0}$ [W/m³] |
|:---|:---:|:---:|:---:|:---:|:---:|
| Brain | 0.49 | 1080 | 3850 | 10.132 | 13400 |
| Lung | 0.28 | 550 | 3718 | CO (cardiac output) | 600 |
| Bone (head/face) | 1.16 | 1500 | 1591 | 0 | 0 |
| Bone | 0.75 | 1357 | 1700 | 0 | 0 |
| Muscle | 0.42 | 1085 | 3768 | 0.538 | 684 |
| Viscera | 0.53 | 1000 | 3697 | 4.31 | 4100 |
| Fat | 0.16 | 850 | 2300 | 0.0036 | 58 |
| Skin | 0.47 | 1085 | 3680 | element-specific¹ | 368 |

¹ Basal skin perfusion per element [L·s⁻¹·m⁻³]: head 5.48, face 11.17, neck 6.80, shoulders 1.01, thorax 1.58, abdomen 1.44, arms 1.10, hands 4.54, legs 1.05, feet 1.50. Blood: $\rho_{bl} = 1069$ kg/m³, $c_{bl} = 3650$ J/(kg·K).

### 2.3 Bioheat equation and numerical scheme

Every tissue node obeys the Pennes (1948) bioheat equation in polar/spherical coordinates:

$$\rho c \frac{\partial T}{\partial t} = k \left( \frac{\partial^{2} T}{\partial r^{2}} + \frac{\omega}{r} \frac{\partial T}{\partial r} \right) + \rho_{bl} c_{bl} w_{bl} (T_{bla} - T) + q_m$$

with $\omega = 1$ (cylinder) / 2 (sphere) and arterial blood temperature $T_{bla}$. The spatial discretisation is a **finite-volume** scheme (nodes at layer outer radii, control-volume faces at midpoints between node radii, series resistance across material interfaces); time integration is **Crank–Nicholson** ($\theta = 0.5$, degrading to fully implicit for $\Delta t > 120$ s) with blood perfusion and boundary terms treated implicitly. Each element forms a tridiagonal system solved by the Thomas algorithm (TDMA); elements are coupled through the central blood pool with two outer iterations per step (active system → circulation → boundary conditions → solve).

## 3. Metabolic heat production

Nodal metabolism is the sum of the basal rate and increments:

$$q_m = q_{m,bas,0} + \Delta q_{m,bas} + q_{m,sh} + q_{m,w}$$

- **Local autonomic regulation (van't Hoff Q₁₀ effect)**: $\Delta q_{m,bas} = q_{m,bas,0}\left[2^{(T - T_0)/10} - 1\right]$, with $T_0$ the node-specific neutral setpoint (§8).
- **Shivering**: $q_{m,sh} = a_{sh,i} \cdot \mathrm{SH} / V_{msc,i}$, applied to muscle layers only; $a_{sh}$ is the distribution coefficient.
- **Exercise**: $q_{m,w} = c_{w,i} \cdot H / V_{msc,i}$, with workload distribution coefficients $c_w$ (standing/sedentary sets, Fiala 1999/2012). The internal whole-body workload:

$$H = \mathrm{act} \cdot \frac{M_{bas,0}}{\mathrm{act}_{bas}} (1 - \eta) - M_{bas,0}, \qquad \eta = \begin{cases} 0 & \mathrm{act} < 1.6 \text{ met} \\ 0.2 \tanh(0.39\,\mathrm{act} - 0.60) & \mathrm{act} \geq 1.6 \text{ met} \end{cases}$$

with $M_{bas,0} = 87.1$ W, $\mathrm{act}_{bas} = 0.8$ met (reclining), and mechanical efficiency $\eta$ (Wyndham regression).

## 4. Blood circulation and counter-current heat exchange

The circulatory model comprises a central blood pool, counter-current heat exchangers (CCX) and tissue perfusion pathways. The venous temperature of an element is the perfusion-weighted tissue temperature:

$$T_{blv} = \frac{\sum_r \beta_r V_r T_r}{\sum_r \beta_r V_r}, \qquad \beta_r = \rho_{bl} c_{bl} w_{bl,r}$$

With the counter-current coefficient $h_x$ [W/K] (Fiala 1999 Table 2: shoulders 0.8, arms 4.13, hands 0.57, legs 6.90, feet 3.40; zero for central elements), the element's arterial temperature is:

$$T_{bla} = \frac{\rho_{bl} c_{bl} \int w_{bl}\,dV \cdot T_{blp} + h_x \cdot T_{blv}}{\rho_{bl} c_{bl} \int w_{bl}\,dV + h_x}$$

The central pool temperature is updated as the perfusion-weighted mean of all venous returns (after CCX rewarming) with relaxation factor $\alpha_{blp}$ (default 0.85). In non-neutral conditions or during exercise, the perfusion of non-skin tissues increases with local metabolism via the gain $\mu_{bl} = 0.932$ K⁻¹ (Stolwijk 1971): $\beta = \beta_0 + \mu_{bl} \Delta q_m$.

## 5. Active regulatory system

The regulatory system takes the sensitivity-weighted mean skin temperature $T_{sk,m}$, the hypothalamus temperature $T_{hy}$ and the (negative) rate of change of mean skin temperature [K/min] as afferent signals, and evaluates four overall effectors via non-linear control equations (Fiala et al. 2001; 2012):

$$\begin{aligned}
\mathrm{SH} &= 10\left[\tanh(0.48\,\Delta T_{sk,m} + 3.62) - 1\right]\Delta T_{sk,m} - 27.9\,\Delta T_{hy} + 1.7\,\Delta T_{sk,m}\,\dot{T}_{sk,m}^{(-)} - 28.6 \\
\mathrm{CS} &= 35\left[\tanh(0.34\,\Delta T_{sk,m} + 1.07) - 1\right]\Delta T_{sk,m} + 3.9\,\Delta T_{sk,m}\,\dot{T}_{sk,m}^{(-)} \\
\mathrm{DL} &= 21\left[\tanh(0.79\,\Delta T_{sk,m} - 0.70) + 1\right]\Delta T_{sk,m} + 32\left[\tanh(3.29\,\Delta T_{hy} - 1.46) + 1\right]\Delta T_{hy} \\
\mathrm{SW} &= \left[0.8\tanh(0.59\,\Delta T_{sk,m} - 0.19) + 1.2\right]\Delta T_{sk,m} + \left[5.7\tanh(1.98\,\Delta T_{hy} - 1.03) + 6.3\right]\Delta T_{hy}
\end{aligned}$$

Limits: SH ∈ [0, 350] W, compensated by exercise heat ($\mathrm{SH} \leftarrow \max(0, \mathrm{SH} - H)$); CS ∈ [0, 600]; SW ∈ [0, 23] g/min; an attenuation factor (default 0.75) applies to SH and SW for seniors (>65 yr).

**Local distribution** (coefficients $a_{sw}, a_{dl}, a_{cs}, a_{sh}$ per Fiala 2012 Table 4, each summing to one):

- Element skin blood flow: $\beta_i = \dfrac{\beta_{0,i} + a_{dl,i}\,\mathrm{DL}}{1 + a_{cs,i}\,\mathrm{CS}\, e^{-\mathrm{DL}/80}} \times 2^{(T_{sk,i} - T_{sk,i,0})/10}$ [W/K]
- Local sweat rate: $\dot{m}_{sw,i} = a_{sw,i}\,\mathrm{SW} \times 2^{(T_{sk,i} - T_{sk,i,0})/10}$ [g/min]
- Shivering/exercise heat: see §3.

## 6. Environmental heat exchange

### 6.1 Convection and radiation

Local convective coefficients follow the Wang (1990) manikin correlations (combined natural/forced convection):

$$h_{c,mix} = \sqrt{a_{nat}\sqrt{|T_{bs} - T_a|} + a_{frc} v_{ar} + a_{mix}}$$

with element-specific coefficients $a_{nat}, a_{frc}, a_{mix}$ (Fiala 1999/2012 Table 3). Long-wave radiation uses the effective radiating-area view factor $\psi_i$ (standing/seated) in the factorized form of the Stefan-Boltzmann law:

$$q_R = \sigma \varepsilon_{bs} \psi_i \left( T_{bs,K}^{2} + T_{env,K}^{2} \right) \left( T_{bs,K} + T_{env,K} \right) (T_{bs} - T_{env})$$

where $T_{bs,K} = T_{bs} + 273.15$ and $T_{env,K} = T_{env} + 273.15$ are absolute temperatures (K). The expression is identical to $\sigma \varepsilon_{bs} \psi_i \left( T_{bs,K}^{4} - T_{env,K}^{4} \right)$: it factors the fourth-power difference into the temperature difference $(T_{bs} - T_{env})$ and a radiative exchange factor, which combines with the convective term into the linearized dry heat-exchange form.

Dry heat exchange combines through the clothing resistance:

$$U_{cl}^* = \frac{1}{R_{cl} + \dfrac{1}{f_{cl}(h_{c,mix} + h_R)}}, \qquad q_{dry} = U_{cl}^* (T_{bs} - T_{env}), \quad T_{env} = \frac{h_c T_a + h_R T_{mrt}}{h_c + h_R}$$

### 6.2 Wind profile

The input wind speed is given at 1.5 m pedestrian height, converted to the 10 m meteorological wind (UTCI convention) and then to element-centre heights via the Oke (1987) logarithmic profile ($z_0 = 0.01$ m): $v_a = v_{10}\,\ln(Z/z_0)/\ln(10/z_0)$. The relative velocity combines walking and air speed in a direction-averaged form: $v_{ar} = \sqrt{v_w^2 + v_a^2}$.

### 6.3 Skin evaporation and sweat accumulation

The evaporation model enforces coupled heat and mass balances at each element's surface (Fiala et al. 2012, Eq. 9):

$$\frac{p_{sk} - p_a}{R_{e,cl}} = \lambda_{H_2O} \frac{d m_{sw}}{A_{sk}\,dt} + \frac{p_{osk,sat} - p_{sk}}{R_{e,osk}}$$

The outer-skin moisture permeability $1/R_{e,osk} = 0.003$ W/(m²·Pa) (ISO 7730) yields a basal wettedness of 6%; the total evaporative resistance $R_{e,cl}$ adds the boundary air layer $0.06/h_c$ to the clothing resistance (Havenith et al. 2012, Eq. 22–23). When the solved surface vapour pressure $p_{sk}$ exceeds saturation $p_{sk,sat}$ it is capped; unevaporated sweat accumulates at the surface (up to 35 g/m², any excess dripping off; Jones & Ogawa 1992). Skin wettedness $w = E_{evap}/E_{max}$.

### 6.4 Respiratory heat loss

Fanger (1973) form (sensible + latent, driven by pulmonary ventilation, i.e. total metabolism $\int q_m dV$):

$$E_{rsp} = 3.233 \int q_m\,dV \left( 0.0277 - 6.5 \times 10^{-5} T_a - 4.91 \times 10^{-6} p_a \right)$$
$$C_{rsp} = 1.44 \times 10^{-3} \int q_m\,dV \left( 32.6 - 0.934\, T_a + 1.96 \times 10^{-4} p_a \right)$$

The total respiratory loss is distributed over the pulmonary tract: lung 50%, face 25%, neck 25%.

## 7. Clothing model

- **Actual environment**: user-specified overall insulation $I_{cl}$ [clo], distributed uniformly (face uncovered), $f_{cl} = 1 + 1.81 I_{cl}$; evaporative resistance $R_{e,cl} = 0.06 I_{cl}/i_m$ ($i_m = 0.38$).
- **Reference environment**: the adaptive UTCI clothing model (Havenith et al. 2012) gives local $I_{cl}$ as exponential functions of air temperature (head/torso/lower arms/hands/upper legs/lower legs/feet), transitioning to specialised cold-protective clothing in extreme cold.
- **Wind and movement corrections**: resultant insulation factor $\mathrm{CORR}\,I_T = \exp[-0.0512(v_{ar} - 0.4) + 0.794 \times 10^{-3}(v_{ar} - 0.4)^2 - 0.0639 v_w]$, air-layer insulation $I_{a,r} = 0.0853(0.92 e^{-0.15 v_{ar} - 0.22 v_w} - 0.0045)$, back-calculated to an $I_{cl}$ correction; vapour-resistance correction $\mathrm{CORR}\,R_{eT} = \exp[-0.468(v_{ar} - 0.15) + 0.080(v_{ar} - 0.15)^2 - 0.874 v_w + 0.358 v_w^2]$ (ISO 9920 / ISO 11079 framework).

## 8. Neutral-state calibration (regulatory setpoints)

All regulatory setpoints ($T_{sk,m,set}$, $T_{hy,set}$, nodal $T_0$, local skin $T_{sk,i,0}$, blood-pool temperature) are obtained from an internal **thermo-neutral steady-state simulation**: nude, reclining 0.8 met, $T_a = T_{sr} = 30$ °C, $v = 0.05$ m/s, rh = 40%, basal perfusion and metabolism (Fiala 1999 Table 3). Regulatory responses therefore vanish at neutrality by construction. The state is self-checked against the published values ($T_{sk,m} = 34.3$ °C, $T_{hy} = 37.0$ °C, $T_{re} = 36.9$ °C), with a remark issued if the deviation exceeds 0.7 K.

## 9. Dynamic Thermal Sensation (DTS)

$$DTS = 3 \tanh\left[ a\,\Delta T_{sk,m} + g + \frac{0.11\,\dot{T}_{sk,m}^{(-)} + 1.91\, e^{-0.681 t}\, \dot{T}_{sk,m,\max}^{(+)}}{1 + g} \right]$$

$$g = 7.94 \exp\left( \frac{-0.902}{\Delta T_{hy} + 0.4} + \frac{7.612}{\Delta T_{sk,m} - 4} \right)$$

with $a = 0.30$ K⁻¹ ($\Delta T_{sk,m} < 0$) / $1.08$ K⁻¹ ($\Delta T_{sk,m} > 0$); $\dot{T}_{sk,m}^{(-)}$ the negative rate of change of mean skin temperature [K/min]; $\dot{T}_{sk,m,\max}^{(+)}$ the peak positive rate decaying as $e^{-0.681t}$ ($t$ in minutes) since its occurrence. Denominator poles are guarded numerically.

## 10. Equivalent temperature (EqT) procedure

Following Bröde et al. (2012):

1. **Actual-environment simulation**: the dynamic model runs for $D$ minutes with the user's subject and environment; seven strain indicators are sampled at $t_1 = 0.25D$ and $t2 = D$: rectal temperature (abdominal visceral core), mean skin temperature (sensitivity-weighted), facial skin temperature, skin blood flow (% of basal), sweat rate [g/min], skin wettedness [%], shivering [W].
2. **Response index**: the 14 variables (7 indicators × 2 time points) are combined linearly as the first principal component:

$$\mathrm{RI} = \sum_i sc_i \frac{x_i - AM_i}{SD_i}$$

with means $AM$, standard deviations $SD$ and scoring coefficients $sc$ from Bröde et al. (2012) Table 2 (e.g. rectal temperature at 30/120 min: AM = 36.99/37.43 °C, SD = 0.39/1.15, sc = 0.097/0.101).
3. **Reference curve**: the response index is precomputed over $T_a \in [-50, 70]$ °C (0.5 K grid) for the reference environment (cached per duration and time step, isotonised), and EqT is obtained by inverse interpolation of the actual index.

Consequently EqT equals the air temperature under reference conditions (self-consistent by definition) and varies continuously with exposure duration, activity, clothing and personal parameters.

## 11. Implementation and data chain

- Solution flow: one-off neutral-state calibration → reference curve (cached by $D$, $\Delta t$) → per-condition actual simulation → response index → EqT → DTS.
- Default time step $\Delta t = 60$ s (Crank–Nicholson with two outer iterations per step); convergence against 30/15 s is recommended under extreme heat and humidity.
- Input chain: structured environment (air temperature, MRT, RH/vapour pressure, 1.5 m wind) → internal conversion to the UTCI 10 m wind convention → hourly EqT / DTS / mean skin temperature / hypothalamus temperature / sweat rate / shivering.
- The anatomy is fixed to the Fiala reference body (73.4 kg); body weight/height inputs currently do not alter the anatomy (documented behaviour).

## 12. Applicability and limitations

- The model has been extensively validated (5–50 °C, 0.8–9 met; typical errors ±1 K in local/mean skin temperature, ±0.3 K in core temperature, ±30 W in shivering/sweating, ±1 scale unit in sensation; Fiala et al. 2012; Psikuta et al. 2012).
- Effects of physical fitness and acclimatisation are not represented (a stated boundary of the original UTCI-Fiala model); cardiac output does not increase with exercise (lung perfusion is held at its basal value).
- Respiratory heat loss follows the Fanger simplification (consistent with UTCI-Fiala); moisture diffusion is modelled as a single outer-skin barrier.
- EqT is a **custom equivalent temperature**: it follows the UTCI definition conceptually but is not numerically identical to the standard UTCI polynomial and should not be labelled as such.

## 13. References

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
