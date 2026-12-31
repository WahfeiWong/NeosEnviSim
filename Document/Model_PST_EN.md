# PST (Physiological Subjective Temperature) Module — Model Documentation

## 1 Overview and Index Definition

PST (Physiological Subjective Temperature) is an outdoor thermal-environment index based on the human heat balance, originating from the MENEX family of man–environment heat exchange models by Błażejczyk; the present implementation corresponds to its MENEX_2005 version (Błażejczyk, 2005). Like PMV, PET and UTCI, PST couples meteorological variables (air temperature, humidity, wind speed, mean radiant temperature) with human factors (metabolism, clothing, activity) within a complete heat-balance framework, but its output takes the form of a *subjective equivalent temperature*: the net heat storage between body and environment is first computed and then inverted into a thermally felt temperature.

MENEX_2005 employs a **two-step steady-state solution** to represent the transition from first exposure to a thermally adapted state:

- **Step 1 (initial steady state):** All heat-flux components are evaluated with the initial mean skin temperature $T_s$ given by an empirical regression, yielding the net body heat storage $S$. From $S$ three pre-adaptation quantities are derived: the Subjective Temperature Index **STI** (°C), the Physiological Strain ratio **PhS** (dimensionless, defined as the ratio of convective to evaporative heat flux, $C/E$), and the Heat Load in man **HL** (dimensionless). STI characterizes the thermal load imposed on the body before thermoregulatory adaptation is triggered.
- **Step 2 (adaptive steady state):** The skin temperature is corrected for the evaporative-cooling effect according to the Step-1 evaporative heat loss, producing the adapted skin temperature $T_{sR}$. The heat balance is then closed once more with respect to the "inner mean radiant temperature" iMRT inside the clothing microclimate, giving the adapted storage $S_R$, from which the final **PST** (°C) and the adapted mean skin temperature **SkinTemp** ($T_{sR}$, °C) are obtained. PST represents the subjective thermal sensation after approximately 15–20 min of exposure, once physiological adaptation is essentially complete; it is the primary output of this module.

The four output indices have distinct roles: **PST/STI** are thermal-sensation scales in temperature units (after/before adaptation); **PhS** indicates the direction (evaporation- vs. convection-dominated heat loss) and intensity of thermoregulation; **HL** indicates the relative load borne by the central thermoregulatory system. Cold/heat stress classification thresholds are given in Section 5.

---

## 2 Human Heat Balance Equation

### 2.1 Balance Equation and Sign Convention

The model reduces the human body to a steady-state "core–skin–clothing" system per unit body surface area (W/m²). The heat balance reads:

$$M + Q + C + E + \text{Res} = S$$

All terms are heat-flux densities relative to the body, with the **sign convention: heat gain positive, heat loss negative**, where:

- $M$: metabolic heat production (W/m²), always positive;
- $Q$: radiative budget (W/m²), $Q = R + L$, composed of short-wave (solar) absorption $R$ and net long-wave radiation $L$;
- $C$: convective heat exchange (W/m²), negative (heat loss) when air is cooler than skin;
- $E$: evaporative heat loss (W/m²), including sweat evaporation and insensible perspiration; negative when dissipating heat;
- $\text{Res}$: respiratory heat loss (W/m²), combining sensible and latent respiration terms;
- $S$: net body heat storage (W/m²). $S<0$ denotes heat loss (cold stress), $S>0$ heat gain (heat stress), and $S=0$ thermal equilibrium.

The metabolic rate $M$ can be estimated automatically from walking speed using the simplified ISO 8996 relation:

$$M = 58 + 70 \cdot v'$$

where $v'$ is the person's velocity relative to the air (m/s). $v'=0$ corresponds to the resting metabolism of 58 W/m² and $v'=1.1$ m/s (walking at about 4 km/h) to 135 W/m²; the auto-computed value is bounded to $[58,\ 400]$ W/m². When the user specifies $M$ directly, the model checks consistency between $M$ and $v'$: if $|M-(58+70\,v')|>30$ W/m² a warning is issued, but the calculation is not interrupted.

### 2.2 Initial Mean Skin Temperature

The Step-1 mean skin temperature follows Błażejczyk's empirical regression:

$$T_s = 26.4 + 0.02138 \cdot \text{MRT} + 0.2095 \cdot t - 0.0185 \cdot f - 0.009 \cdot v_a + 0.6 \cdot (I_{cl} - 1) + 0.00128 \cdot M$$

where MRT is the mean radiant temperature (°C), $t$ air temperature (°C), $f$ relative humidity (%), $v_a$ wind speed (m/s), $I_{cl}$ clothing insulation (clo), and $M$ metabolic rate (W/m²). The result is constrained to the physiologically plausible range $[22.0,\ 37.5]$ °C.

### 2.3 Constitutive Formulas of the Heat Fluxes

**Radiative budget.** The model splits environmental long-wave radiation into ground and atmospheric parts and combines them with the body's long-wave emission into the net long-wave radiation:

$$L_g = \varepsilon_s \, \sigma \, (273 + T_g)^4$$

$$L_a = \varepsilon_s \, \sigma \, (273 + t)^4 \left(0.82 - 0.25 \cdot 10^{-0.094\, e}\right)$$

$$L_s = \varepsilon_h \, \sigma \, (273 + T_s)^4$$

$$L = \left(0.5\,L_g + 0.5\,L_a - L_s\right) \cdot I_{rc}$$

where $T_g$ is the ground surface temperature (°C), $e$ the actual vapour pressure (hPa), $\varepsilon_s=0.97$ the emissivity of natural surfaces, $\varepsilon_h=0.95$ the emissivity of the human body, $\sigma = 5.667\times10^{-8}$ W/(m²·K⁴) the Stefan-Boltzmann constant, and $I_{rc}$ the clothing reduction coefficient for sensible heat exchange (Section 3). The 0.5 weights for ground and atmospheric long-wave approximate the hemispherical view factors of an upright human body.

**Absorbed solar radiation.** The model does not explicitly decompose direct and diffuse radiation; instead it retrieves the total short-wave absorption through the mean radiant temperature:

$$R = \left[\varepsilon_h\,\sigma\,(273+\text{MRT})^4 - \varepsilon_s\,\sigma\,(273+t)^4\right] \cdot I_{rc}$$

MRT is therefore the only channel through which short-wave radiation enters the balance and must be provided by an external radiation model (e.g., globe-thermometer method, RayMan, or the MRT module of this plugin), already accounting for direct beam, sky diffuse radiation, ground reflection and surrounding long-wave exchange.

**Convective heat exchange:**

$$C = h_c \cdot (t - T_s) \cdot I_{rc}$$

**Evaporative heat loss:**

$$E = h_e \cdot (e - e_s) \cdot w \cdot I_e - \left[0.42\cdot(M - 58) - 5.04\right]$$

where $h_e$ is the evaporative heat-transfer coefficient, $e_s$ the saturated vapour pressure at skin temperature, $w$ the skin wettedness, and $I_e$ the clothing reduction coefficient for evaporation (all in Section 4); the bracketed term $0.42(M-58)-5.04$ is the baseline sweat-related latent heat growing with activity level.

**Respiratory heat loss:**

$$\text{Res} = 0.0014 \cdot M \cdot (t - 35) + 0.0173 \cdot M \cdot (0.1\,e - 5.624)$$

The first term is sensible respiration (referenced to a 35 °C exhaled-air temperature), the second is latent respiration.

**Net body heat storage:**

$$S = M + Q + C + E + \text{Res}, \qquad Q = R + L$$

### 2.4 Two-Step Solution Procedure

Once Step 1 yields $S$, the pre-adaptation indices STI, PhS and HL are derived directly. Step 2 accounts for the cooling effect of sweat evaporation on the skin: whenever the Step-1 evaporative heat loss satisfies $E < -50$ W/m², pronounced evaporative regulation is active and the skin temperature is corrected downward:

$$\Delta T_s = \begin{cases} 0.066\,(E + 50) & E < -50\ \text{W/m}^2 \\ 0 & E \geq -50\ \text{W/m}^2 \end{cases}$$

$$T_{sR} = \text{clip}\left(T_s + \Delta T_s,\ 22.0,\ 37.5\right)\ [^\circ\text{C}]$$

Holding $M$, $R$ and $\text{Res}$ fixed, the long-wave, convective and evaporative terms are then re-evaluated with $T_{sR}$ and the inner mean radiant temperature iMRT to obtain the adapted storage $S_R$, from which PST is finally computed. Step 2 is a **single-pass** correction without iteration.

---

## 3 Clothing and Convective/Radiative Heat Transfer

### 3.1 Clothing Insulation

Clothing insulation $I_{cl}$ (clo) can be obtained in two ways. The temperature-adaptive option uses the MENEX_2005 climate–clothing regression:

$$
I_{cl} = \begin{cases}
3.0 & t < -30\,^\circ\text{C} \\
1.691 - 0.0436 \cdot t & -30 \leq t \leq 25\,^\circ\text{C} \\
0.6 & t > 25\,^\circ\text{C}
\end{cases}$$

which assumes pedestrians adapt their clothing to air temperature. Alternatively, the user may prescribe a fixed $I_{cl}$ (e.g., the typical summer value 0.8 clo). In both cases the final $I_{cl}$ is bounded to $[0.1,\ 3.5]$ clo.

### 3.2 Ground Surface Temperature Estimation

The ground surface temperature $T_g$ feeds the ground long-wave term $L_g$. When estimated automatically, sky conditions are distinguished by cloud cover $N$ (%):

$$T_g = \begin{cases}
t & N \geq 80\ \% \\
1.25\,t & N < 80\ \%\ \text{and}\ t \geq 0\,^\circ\text{C} \\
0.9\,t & N < 80\ \%\ \text{and}\ t < 0\,^\circ\text{C}
\end{cases}$$

i.e., under overcast skies the ground closely follows air temperature, while under clear skies it warms more strongly during the day and radiatively cools slightly below air temperature at night. A measured or simulated $T_g$ may also be supplied directly.

### 3.3 Combined Air Velocity and Transfer Coefficients

The driving velocity for convection and evaporation is the sum of wind speed and body motion:

$$v = v_a + v', \qquad v \geq 0.1\ \text{m/s}$$

**Combined convective–radiative transfer coefficient** $h_c$ [W/(m²·K)]:

$$h_c = \left(0.013\,p - 0.04\,t - 0.503\right) \cdot v^{0.4}, \qquad h_c \geq 0.5$$

where $p$ is atmospheric pressure (hPa). The expression accounts for the influence of pressure and temperature on air properties.

**Clothing heat-transfer coefficient** $h_c'$ [W/(m²·K)], representing conduction through the clothing layer:

$$h_c' = \frac{\left(0.013\,p - 0.04\,t - 0.503\right) \cdot 0.53}{I_{cl}\,\left(1 - 0.27\,v^{0.4}\right)}, \qquad h_c' \geq 0.1$$

The denominator term $1-0.27\,v^{0.4}$ describes wind penetration into the insulating clothing layer; the denominator is protected by a 0.01 lower bound.

### 3.4 Clothing Reduction Coefficients

**Sensible-heat reduction coefficient** $I_{rc}$ (dimensionless), expressing the attenuation of sensible (convective plus radiative) exchange by clothing:

$$I_{rc} = \frac{h_c'}{h_c' + h_c + 21.55\times10^{-8}\,T^3}, \qquad I_{rc} \in [0.001,\ 1.0]$$

where $T = 273 + t$ (K) and $21.55\times10^{-8}\,T^3$ is the linearized radiative coefficient. $I_{rc}=1$ corresponds to the nude body, values near 0 to strong insulation.

**Evaporative reduction coefficient** $I_e$ (dimensionless):

$$I_e = \frac{h_c'}{h_c' + h_c}, \qquad I_e \in [0.001,\ 1.0]$$

---

## 4 Evaporation and Humidity Channels

### 4.1 Evaporative Heat-Transfer Coefficient

$$h_e = \frac{\left[t\left(0.00006\,t - 0.00002\,p + 0.011\right) + 0.02\,p - 0.773\right] \cdot 0.53}{I_{cl}\,\left(1 - 0.27\,v^{0.4}\right)}, \qquad h_e \geq 0.01$$

in W/(m²·hPa). As for $h_c'$, clothing and wind act on evaporation through the same denominator term.

### 4.2 Skin Saturated Vapour Pressure and Skin Wettedness

The saturated vapour pressure at skin temperature uses the exponential approximation:

$$e_s = \exp\left(0.058\,T_s + 2.003\right)\ \text{[hPa]}$$

The skin wettedness $w$ (dimensionless fraction of skin covered by sweat) varies piecewise with skin temperature:

$$
w = \begin{cases}
1.0 & T_s > 36.5\,^\circ\text{C} \\
\dfrac{1.031}{37.5 - T_s} - 0.065 & 22.0 \leq T_s \leq 36.5\,^\circ\text{C} \\
0.001 & T_s < 22.0\,^\circ\text{C}
\end{cases}
\qquad w \in [0.001,\ 1.0]$$

Physically, the higher the skin temperature, the more profuse the thermoregulatory sweating, and the closer the skin surface is to full wetting.

### 4.3 Dual Humidity Channels and Consistency

The model consumes humidity information along two paths: (i) the actual vapour pressure $e$ enters the atmospheric long-wave $L_a$, the evaporation driving gradient $(e-e_s)$ and latent respiration; (ii) the relative humidity $f$ enters the skin-temperature regression (Section 2.2) and the Step-2 clothing vapour pressure $e^*$ (Section 4.4). To prevent the two channels from contradicting each other, the meteorological preprocessing applies the following rules:

- **AutoVP = true (default):** the saturated vapour pressure $e_s(t)$ is computed from air temperature via the Goff–Gratch formula, and the actual vapour pressure follows as $e = e_s(t)\cdot f/100$;
- **AutoVP = false:** the actual vapour pressure $e$ (hPa) must be supplied directly; the relative humidity is then back-calculated with the same Goff–Gratch saturation value as $f = \text{clip}(100\,e/e_s(t),\ 0,\ 100)$, keeping the RH channel consistent with the VP channel;
- In either mode the relative humidity $f$ is always required and always validated against $[0,\ 100]$ %; if the resulting vapour pressure is non-positive it is reset to 0.01 hPa with a warning.

The Goff–Gratch saturation formula has separate water and ice branches ($T=273.15+t$ K, $T_{st}=373.16$ K, $e_{st}=1013.246$ hPa; $T_0=273.16$ K, $e_0=6.1071$ hPa).

Over water ($t \geq 0$ °C):

$$\begin{aligned}
\log_{10} e_s =\ & -7.90298\left(\frac{T_{st}}{T}-1\right) + 5.02808\log_{10}\frac{T_{st}}{T} \\
& - 1.3816\times10^{-7}\left(10^{\,11.344\,(1-T/T_{st})}-1\right) \\
& + 8.1328\times10^{-3}\left(10^{\,-3.49149\,(T_{st}/T-1)}-1\right) + \log_{10} e_{st}
\end{aligned}$$

Over ice ($t < 0$ °C):

$$\log_{10} e_s = -9.09718\left(\frac{T_0}{T}-1\right) - 3.56654\log_{10}\frac{T_0}{T} + 0.876793\left(1-\frac{T}{T_0}\right) + \log_{10} e_0$$

### 4.4 Vapour Pressure Inside Clothing in the Adaptive State

In Step 2 the evaporation driving gradient is redefined between the vapour pressure $e^*$ inside the clothing microclimate and the saturated vapour pressure at the adapted skin temperature. $e^*$ is estimated from iMRT and relative humidity with a Magnus-type formula:

$$e^* = 6.12 \cdot 10^{\frac{7.5\,\text{iMRT}}{237.7+\text{iMRT}}} \cdot 0.01\,f\ \text{[hPa]}$$

The adapted evaporative heat loss is accordingly rewritten as:

$$E_R = h_e\,\sqrt{v}\,\left(e^* - e_{sR}\right)\,w_R\,I_e - \left[0.42\,(M-58) - 5.04\right]$$

where $e_{sR}=\exp(0.058\,T_{sR}+2.003)$ and $w_R$ follows the piecewise formula of Section 4.2 evaluated at $T_{sR}$. Compared with Step 1, an additional $\sqrt{v}$ wind factor strengthens the sensitivity of evaporation to the environment.

---

## 5 PST Solution and Stress Classification

### 5.1 Inversion from Heat Storage to Subjective Temperature

The model assumes that the deviation of the subjectively felt temperature from its reference equals the equivalent black-body temperature difference obtained by transforming $|S|^{0.75}$ through the Stefan–Boltzmann law. Define the temperature correction:

$$\Delta\Theta(X) = \left[\frac{|X|^{0.75}}{\varepsilon_h\,\sigma} + 273^4\right]^{0.25} - 273\ [^{\circ}\mathrm{C}]$$

**STI (Step 1)** takes MRT as its reference temperature, with the cold/hot end decided by the sign of the storage:

$$\text{STI} = \begin{cases} \text{MRT} - \Delta\Theta(S) & S < 0 \\ \text{MRT} + \Delta\Theta(S) & S \geq 0 \end{cases}$$

**PST (Step 2)** takes the inner mean radiant temperature iMRT as its reference:

$$\text{PST} = \begin{cases} \text{iMRT} - \Delta\Theta(S_R) & S_R < 0 \\ \text{iMRT} + \Delta\Theta(S_R) & S_R \geq 0 \end{cases}$$

When $S=0$ (or $S_R=0$), $\Delta\Theta=0$ and PST degenerates to iMRT, i.e., under thermal equilibrium the subjective temperature equals the equivalent radiative temperature of the clothing microenvironment. The solution is a closed-form algebraic inversion requiring no iteration.

### 5.2 Inner Mean Radiant Temperature iMRT

The mean radiant temperature of the clothing microclimate is derived from the radiative balance of the clothing cavity:

$$\text{iMRT} = \left[\frac{R + L + L_s}{\varepsilon_h\,\sigma}\right]^{0.25} - 273\ [^{\circ}\mathrm{C}]$$

with $L$ and $L_s$ taken from Step 1. The expression expands equivalently to:

$$\text{iMRT} = \left[\frac{R + (0.5\,L_a + 0.5\,L_g)\,I_{rc} + L_s\,(1-I_{rc})}{\varepsilon_h\,\sigma}\right]^{0.25} - 273$$

and satisfies two boundary conditions: for $I_{rc}=1$ (no clothing) with MRT $=t$, iMRT $\to$ MRT; for $I_{rc}\to 0$ (ideal insulation), iMRT $\to T_s$.

### 5.3 Closing Step 2

Holding $M$, $R$ and $\text{Res}$ fixed, the adaptive state re-evaluates in sequence:

$$L_{sR} = \varepsilon_h\,\sigma\,(273+T_{sR})^4,\qquad L_R = (0.5\,L_g+0.5\,L_a-L_{sR})\,I_{rc}$$

$$Q_R = R + L_R,\qquad C_R = h_c\,(\text{iMRT}-T_{sR})\,I_{rc}$$

$$S_R = M + Q_R + C_R + E_R + \text{Res}$$

with $E_R$ from Section 4.4.

### 5.4 Physiological Strain Ratio PhS

$$\text{PhS} = \frac{C}{E}$$

The ratio indicates the direction and intensity of thermoregulation: when heat is dissipated mainly by convection (large PhS) the environment is cold; when dissipation relies on sweat evaporation (small or negative PhS — convection reverses to heat gain) the environment is hot. Numerical safeguard: when $|E| < 10^{-3}$ W/m² the ratio diverges, and a signed extremum $\pm 1000$ is assigned according to the sign of the evaporative flux ($+1000$ if $E>0$, $-1000$ if $E<0$). Classification:

| PhS | Physiological strain category |
|:---:|:---|
| $<0$ | Extreme hot strain |
| $0 \sim 0.24$ | Great hot strain |
| $0.25 \sim 0.74$ | Moderate hot strain |
| $0.75 \sim 1.50$ | Thermoneutral (slight strain) |
| $1.51 \sim 4.00$ | Moderate cold strain |
| $4.01 \sim 8.00$ | Great cold strain |
| $>8.00$ | Extreme cold strain |

### 5.5 Heat Load in Man HL

HL is constructed jointly from the Step-1 storage $S$ and evaporative loss $E$, characterizing the relative load on the central thermoregulatory system. Let $R^{+}=\max(0,\,R)$ (the MENEX exponent term assumes non-negative absorbed solar radiation; at night, when the radiative budget is negative, only the clamped value enters the exponent while the signed $R$ is retained in the energy balance), and let the base be $B=\max\!\left(0,\ \dfrac{S+1000}{1000}\right)$ (a non-negativity safeguard: a negative base raised to the fractional exponents $5/(1+R)$ or $2-1/(1+R)$ would yield NaN in the extreme case $S<-1000$ W/m²). Then:

$$
\text{HL} = \begin{cases}
B^{\,\frac{5}{1+R^{+}}} & S<0,\ E\geq-50 \\[4pt]
B^{\,2-\frac{1}{1+R^{+}}} & S\geq0,\ E\geq-50 \\[4pt]
\dfrac{E}{-50}\cdot B^{\,\frac{5}{1+R^{+}}} & S<0,\ E<-50 \\[4pt]
\dfrac{E}{-50}\cdot B^{\,2-\frac{1}{1+R^{+}}} & S\geq0,\ E<-50
\end{cases}
$$

Under strong evaporative cooling ($E<-50$ W/m²), HL is amplified linearly by the factor $E/(-50)$. Classification:

| HL | Heat load category |
|:---:|:---|
| $\leq 0.250$ | Extreme cold stress |
| $0.251 \sim 0.820$ | Great cold stress |
| $0.821 \sim 0.975$ | Moderate cold stress |
| $0.976 \sim 1.025$ | Thermoneutral |
| $1.026 \sim 1.180$ | Moderate hot load |
| $1.181 \sim 1.750$ | Great hot load |
| $\geq 1.751$ | Extreme hot load |

### 5.6 Thermal Sensation Scales of PST and STI

| PST (°C) | Thermal sensation |
|:---:|:---|
| $<-36$ | Frosty |
| $-36 \sim -16.1$ | Very cold |
| $-16 \sim 4$ | Cold |
| $4.1 \sim 14$ | Cool |
| $14.1 \sim 24$ | Comfortable |
| $24.1 \sim 34$ | Warm |
| $34.1 \sim 44$ | Hot |
| $44.1 \sim 54$ | Very hot |
| $>54$ | Sweltering |

| STI (°C) | Thermal sensation |
|:---:|:---|
| $<-38$ | Extremely cold |
| $-38 \sim -20.1$ | Very cold |
| $-20 \sim -0.5$ | Cold |
| $-0.4 \sim 22.5$ | Cool |
| $22.6 \sim 31.9$ | Comfortable |
| $32 \sim 45.9$ | Warm |
| $46 \sim 54.9$ | Hot |
| $55 \sim 69.9$ | Very hot |
| $\geq 70$ | Sweltering |

---

## 6 Parameter Description

### 6.1 Meteorological Parameters

| Symbol | Meaning | Unit | Value / Source |
|:---:|:---|:---:|:---|
| $t$ | Air dry-bulb temperature | °C | Measured or meteorological data; default 26 |
| $v_a$ | Wind speed (**at 1.1 m height**) | m/s | Measured or height-converted; default 0.5 |
| $f$ | Relative humidity | % | Always required, validated to $[0,100]$; default 50 |
| $e$ | Actual vapour pressure | hPa | With AutoVP=true computed from the Goff–Gratch formula and $f$; with AutoVP=false supplied directly, with $f$ back-calculated |
| $p$ | Atmospheric pressure | hPa | Default 1013.25 (falls back to standard pressure if $\leq0$) |
| MRT | Mean radiant temperature | °C | Provided by external radiation modelling (globe thermometer, RayMan, or the MRT module); default 30 |
| $N$ | Cloud cover | % | $[0,100]$; used only for automatic $T_g$ estimation; default 0 |
| $T_g$ | Ground surface temperature | °C | Automatically estimated (cloud-cover correction) or entered directly; default follows air temperature |

### 6.2 Human Parameters

| Symbol | Meaning | Unit | Value / Source |
|:---:|:---|:---:|:---|
| $M$ | Metabolic heat production | W/m² | Automatic: $M=58+70\,v'$ (ISO 8996, clipped to $[58,400]$), or entered directly ($\geq58$); default 135 |
| $v'$ | Velocity of body motion | m/s | Default 1.1 (walking at ~4 km/h); range 0–3 |
| $I_{cl}$ | Clothing insulation | clo | Temperature-adaptive formula or direct input; clipped to $[0.1,3.5]$; default 0.8 (manual) |
| Alb | Clothing surface solar albedo | % | **Reserved field of MENEX_2005, not used in the computation**; short-wave radiation enters the model wholly through MRT, so the effect of albedo should be represented by the external MRT simulation; default 30, range 0–100 |

### 6.3 Physical Constants and Bounds of Internal Variables

| Symbol | Meaning | Value / Constraint |
|:---:|:---|:---|
| $\sigma$ | Stefan–Boltzmann constant | $5.667\times10^{-8}$ W/(m²·K⁴) |
| $\varepsilon_s$ | Emissivity of natural surfaces | 0.97 |
| $\varepsilon_h$ | Emissivity of the human body | 0.95 |
| $T_s,\ T_{sR}$ | Mean skin temperature | Clipped to $[22.0,\ 37.5]$ °C |
| $w,\ w_R$ | Skin wettedness | Clipped to $[0.001,\ 1.0]$ |
| $I_{rc},\ I_e$ | Clothing reduction coefficients for sensible heat / evaporation | Clipped to $[0.001,\ 1.0]$ |
| $h_c$ | Combined convective–radiative coefficient | $\geq 0.5$ W/(m²·K) |
| $h_c'$ | Clothing heat-transfer coefficient | $\geq 0.1$ W/(m²·K) |
| $h_e$ | Evaporative heat-transfer coefficient | $\geq 0.01$ W/(m²·hPa) |

---

## 7 Numerical Implementation and Data Chain

**Data flow.** The computation communicates through structured data: meteorological inputs are preprocessed (vapour pressure, ground temperature) into a weather data set, human inputs (metabolic rate, clothing) into a human parameter set, and both enter the core solver executing the two-step algorithm of Sections 2–5. The solver returns PST, STI, PhS (value and category text), HL and the adapted skin temperature $T_{sR}$.

**Wind-speed height convention.** The wind-speed input of this module is defined at **1.1 m height (body centre-of-gravity level)**. Other modules in the data chain may use different conventions: UTCI calculations generally take the standard meteorological 10 m wind and reduce it internally to 1.1 m, while some human–environment heat-transfer (HTE) modules use wind at 1.5 m. Before feeding wind data into the PST module, the appropriate height conversion (e.g., logarithmic or power-law wind profile) must be completed to avoid systematic bias from mixing different height conventions.

**Humidity channels.** The preprocessing guarantees consistency between the RH and VP humidity channels (Section 4.3): with AutoVP=true the vapour pressure is derived from RH; with AutoVP=false the RH is back-derived from the supplied vapour pressure, so the two can never contradict each other. RH is always validated against $[0,100]$ %.

**Numerical safeguards.** Lower bounds are enforced at every potentially singular location: combined velocity $v\geq0.1$ m/s; the denominators of $h_c'$ and $h_e$ are $\geq0.01$; the HL base $B\geq0$ and exponent input $R^{+}\geq0$; PhS takes the signed extremum $\pm1000$ for $|E|<10^{-3}$. Physiological variables such as skin temperature, wettedness and the reduction coefficients are clipped to physiologically and physically plausible ranges (Section 6.3).

**Validity-range monitoring.** When the adapted net heat storage exceeds $|S_R|>200$ W/m², the model judges the environmental conditions to be potentially outside the calibrated range of MENEX_2005 and issues a warning recommending indices better suited to extreme conditions (e.g., UTCI, PET), or a check of the MRT input.

---

## 8 Limitations

1. **Steady-state assumption:** the model is a two-state (initial + adapted) approximation without transient thermal inertia or time-varying boundaries; for rapidly changing weather or intermittent activity its results should be interpreted as equivalent steady-state descriptions.
2. **Single-pass adaptation:** Step 2 applies only one evaporative-cooling correction to the skin temperature without iterating to convergence; under strong evaporation the depth of adaptation may be underestimated.
3. **External MRT dependency:** short-wave radiation is not decomposed inside the model and enters the balance exclusively through MRT; the quality of the MRT input (including its treatment of albedo, shading and surface temperatures) directly determines the reliability of PST under strong solar load. The clothing albedo parameter is a reserved field and does not participate in this model.
4. **Empirical regressions:** the initial skin temperature $T_s$, the wettedness $w$ and the climate-adaptive clothing relation are regressions calibrated for specific populations and climates; extrapolation to extreme cold/heat, high humidity, or special groups (children, elderly) degrades accuracy, and $|S_R|>200$ W/m² is regarded as outside the applicable range.
5. **Wind-height convention:** wind speed is defined at 1.1 m height; using observations at other heights (10 m, 1.5 m) without conversion introduces bias.
6. **Uniform-clothing and posture assumptions:** the model assumes uniform whole-body clothing and an upright standing posture (equal 0.5 weights for ground and atmospheric long-wave); it is not applicable to strongly non-uniform clothing or to reclined postures.

---

## 9 References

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
