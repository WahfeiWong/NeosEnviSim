# Soil Thermal Physics Module: Model Methodology Documentation

## 1. Overview and Scope

This module simulates ground surface temperature and the surface energy balance over bare soil and uniform land surfaces, providing lower-boundary heat fluxes and surface temperature boundary conditions for microclimate and building-environment simulations. The model consists of three coupled sub-models:

| Sub-model | Method | Key references |
|---|---|---|
| Soil temperature dynamics | Force-Restore two-layer scheme | Deardorff (1978); Noilhan & Planton (1989) |
| Surface latent heat (evaporation) | Penman–Monteith single-source model / simplified $\beta$ method | Allen et al. (1998, FAO-56); Noilhan & Planton (1989); Kondo & Saigusa (1994) |
| Surface-layer turbulent transfer | Neutral logarithmic wind profile + bulk-Richardson-number stability correction | Louis (1979) |

The model state variables are the top-layer temperature $T_1$ and the deep-layer temperature $T_2$, characterised by the diurnal time scale ($\tau_1 = 24\ \mathrm{h}$) and a longer time scale ($\tau_2$, representing the seasonal thermal inertia of the deep layer), respectively. Within each time step, the model solves the surface energy balance

$$R_n = H + LE + G$$

by fixed-point iteration so that the equation closes exactly. The model is driven by EPW hourly weather records (dry-bulb temperature, relative humidity, atmospheric pressure, global horizontal radiation, horizontal infrared radiation, wind speed, etc.), and produces hourly $T_1$, $T_2$, $R_n$, $H$, $LE$, $G$, the moisture availability factor $\beta$, the aerodynamic resistance $r_a$, the soil surface resistance $r_s$, and the evapotranspiration $ET$.

Scope of application:

- Bare soil, sparse low vegetation, and uniform artificial surfaces (asphalt, concrete);
- Hourly and sub-hourly (sub-step) time scales, with simulation lengths from several days to a full year;
- A single-layer surface scheme coupled as a lower-boundary module to microclimate, building-energy, and outdoor thermal-comfort models.

---

## 2. Physical Model

### 2.1 Surface Energy Balance

$$R_n = H + LE + G$$

Sign convention: $R_n$ is positive downward (toward the surface); $H$ and $LE$ are positive upward (away from the surface); $G$ is positive downward (into the soil). The model iterates within every sub-step so that this equation holds exactly; when the latent heat flux is clipped at its physical upper bound, the excess energy is redistributed in fixed proportions (see §2.5.6), maintaining energy closure under all conditions.

| Flux | Symbol | Unit | Description |
|---|---|---|---|
| Net radiation | $R_n$ | $\mathrm{W/m^2}$ | Sum of net shortwave and longwave radiation |
| Sensible heat flux | $H$ | $\mathrm{W/m^2}$ | Turbulent heat exchange between surface and air |
| Latent heat flux | $LE$ | $\mathrm{W/m^2}$ | Energy consumed by surface evaporation |
| Ground heat flux | $G$ | $\mathrm{W/m^2}$ | Heat conducted into the soil (energy-balance residual) |

### 2.2 Net Shortwave Radiation

$$R_{n,sw} = (1 - \alpha_s)\,K^{\downarrow}, \qquad K^{\downarrow} = \frac{GHI}{\Delta t_h}$$

The EPW global horizontal irradiation $GHI$ is an accumulation over the preceding hour ($\mathrm{Wh/m^2}$); dividing by the step length in hours $\Delta t_h$ yields the mean irradiance $K^{\downarrow}$ ($\mathrm{W/m^2}$) over the step. $\alpha_s$ is the surface shortwave albedo.

### 2.3 Net Longwave Radiation

$$R_{n,lw} = \varepsilon_s\left(L^{\downarrow} - \sigma T_{g,\mathrm{K}}^{4}\right)$$

$$R_n = R_{n,sw} + R_{n,lw}$$

where $L^{\downarrow}$ is the downwelling atmospheric longwave radiation (taken from the EPW horizontal infrared field, $\mathrm{W/m^2}$), $T_{g,\mathrm{K}} = T_g + 273.15$ is the absolute surface temperature, and $\sigma = 5.67\times10^{-8}\ \mathrm{W/(m^2\,K^4)}$. The surface is treated as a grey body, with longwave absorptivity equal to the emissivity $\varepsilon_s$.

### 2.4 Sensible Heat Flux

$$H = \rho_a c_p\,\frac{T_g - T_a}{r_a}$$

where $\rho_a c_p$ is the volumetric heat capacity of air at constant pressure ($\rho_a$ from the ideal gas law, $c_p = 1004\ \mathrm{J/(kg\,K)}$), $T_g$ is the state variable $T_1$, $T_a$ is the air temperature, and $r_a$ is the aerodynamic resistance (§2.7).

### 2.5 Latent Heat Flux and the Evaporation Model Chain

Three latent heat formulations are available: the Penman–Monteith single-source model (recommended), the simplified $\beta$ method, and a no-latent-heat option. All three share the same moisture availability factor $\beta$ and the same energy-redistribution mechanism.

#### 2.5.1 Penman–Monteith Single-Source Model

For bare soil or a uniform surface, the single-source Penman–Monteith equation reads

$$LE = \frac{\Delta\,(R_n - G) + \rho_a c_p\,D_g\,/\,r_a}{\Delta + \gamma\,(1 + r_s / r_a)}$$

where $\Delta$ is the slope of the saturation vapour pressure curve at surface temperature, $\gamma$ is the psychrometric constant, $r_s$ is the soil surface resistance, and $D_g$ is the vapour pressure deficit defined at surface temperature:

$$D_g = \max\big(0,\ e_s(T_g) - e_a\big)$$

Because $G = R_n - H - LE$, $G$ appears on both sides of the equation; the available-energy term $(R_n - G)$ is therefore solved iteratively, coupled to the surface energy balance (see §4.3).

#### 2.5.2 Simplified $\beta$ Method

$$LE = \beta\,\frac{\rho_a c_p}{\gamma}\,\frac{D_g}{\max(r_a,\ 10\ \mathrm{s/m})}$$

where $\beta$ is provided by the unified moisture parameterisation (§2.5.4), i.e. the simplified method and the Penman–Monteith method are driven by the same set of soil-moisture settings. The denominator applies a lower bound of $10\ \mathrm{s/m}$ on $r_a$ to avoid singular behaviour under strongly unstable conditions.

#### 2.5.3 No Latent Heat

$$LE = 0, \qquad \beta = 0, \qquad r_s = 0$$

Intended for completely dry surfaces or sensitivity analyses.

#### 2.5.4 Moisture Availability Factor $\beta$

$$\beta = \mathrm{clip}\big(\beta^{*},\ \beta_{\min},\ 1\big)$$

with $\beta^{*}$ given by the selected method:

**(a) ISBA / Noilhan scheme**

$$\beta^{*} = \frac{w_g}{w_{sat}}$$

**(b) Direct specification**

$$\beta^{*} = \beta_{\mathrm{user}}$$

**(c) Kondo–Saigusa parameterisation**

Define the normalised moisture ratio $r = w_g / w_{sat}$ and the sigmoid function $S(x) = \big[1 + e^{-b\,(x - a)}\big]^{-1}$; then

$$\beta^{*} = \frac{S(r) - S(0)}{S(1) - S(0)}$$

This normalises the raw sigmoid at both ends: $\beta^{*} = 0$ for dry soil ($r = 0$) and $\beta^{*} = 1$ at saturation ($r = 1$). The threshold parameter $a$ and the steepness parameter $b$ depend on the soil texture index (see §3.3).

**(d) Power law**

$$\beta^{*} = \left(\frac{w_g}{w_{sat}}\right)^{n_\beta}$$

When a forced wet surface is enabled (`ForceWetSurface`), $\beta = \mathrm{clip}(\beta_{\mathrm{wet}},\ \beta_{\min},\ 1)$ takes priority, representing short wet periods after rainfall or irrigation.

#### 2.5.5 Soil Surface Resistance $r_s$

An ISBA-type exponential parameterisation is used:

$$r_s = \min\Big(r_{s,\max},\ r_{s,\min}\exp\big[a_s\,(1 - \beta)\big]\Big)$$

Boundary behaviour: $r_s = r_{s,\min}$ at saturation ($\beta \geq 1$); $r_s = r_{s,\max}$ for dry soil ($\beta \leq 0.01$). $r_s$ may also be specified directly by the user, in which case the parameterisation is bypassed.

#### 2.5.6 Latent-Heat Upper Bound and Energy Redistribution

The latent heat flux is bounded by the physical upper limit $LE_{\max}$:

$$LE_c = \min\big(LE_{\max},\ \max(0,\ LE)\big), \qquad \Delta LE = LE - LE_c$$

When the clipped excess $\Delta LE > 1\ \mathrm{W/m^2}$, 40% of the excess is assigned to the sensible heat flux, and the remainder enters the ground heat flux through the energy-balance residual:

$$H \leftarrow H + 0.4\,\Delta LE, \qquad G \leftarrow R_n - H - LE_c$$

This mechanism applies uniformly to all latent heat methods and guarantees that $R_n = H + LE + G$ closes exactly under all conditions.

### 2.6 Force-Restore Soil Temperature Equations

The top-layer (diurnal) and deep-layer temperatures satisfy

$$\frac{dT_1}{dt} = \frac{2}{\rho C\, d_1}\,G - \frac{2\pi}{\tau_1}\,(T_1 - T_2)$$

$$\frac{dT_2}{dt} = \frac{1}{\rho C\, d_2}\,G + \frac{2\pi}{\tau_2}\,(T_1 - T_2)$$

where the restore-term coefficients $2\pi/\tau_1$ and $2\pi/\tau_2$ correspond to relaxation over the diurnal and deep slow-varying cycles, respectively. The time constants are

$$\tau_1 = 86400\ \mathrm{s}\ (24\ \mathrm{h}), \qquad \tau_2 = \mathrm{clip}\Big(\tau_1\,\frac{d_2}{0.5\ \mathrm{m}},\ \tau_1,\ 10\,\tau_1\Big)$$

$\rho C$ is the soil volumetric heat capacity, taken from the soil-type presets (§3.1); $d_1$ and $d_2$ are the top-layer and deep-layer thicknesses.

### 2.7 Surface-Layer Resistance and Stability Correction

The EPW wind speed is a 10 m reference value and is converted to the measurement height $z$ with a neutral logarithmic profile:

$$u(z) = u_{10}\,\frac{\ln(z / z_{0m})}{\ln(10 / z_{0m})}$$

No conversion is applied when $z \leq 1.5\,z_{0m}$ or $z_{0m} \geq 10\ \mathrm{m}$, in which case $u(z) = u_{10}$; wind speed is bounded below by $0.1\ \mathrm{m/s}$.

The aerodynamic resistance under neutral conditions is

$$r_a = \frac{\ln(z / z_{0m})\,\ln(z / z_{0h})}{\kappa^{2}\,u(z)}, \qquad r_a \in [r_{a,\min},\ r_{a,\max}]$$

The optional stability correction uses the bulk Richardson number as the stability parameter:

$$Ri = \frac{g\,(T_g - T_a)\,z}{(T_a + 273.15)\,u^{2}(z)}$$

The resistance is corrected following the Louis (1979) parameterisation:

$$f_{\mathrm{stab}} = \begin{cases}
\big(1 + c\sqrt{-Ri}\big)^{-1}, & Ri < 0 \quad \text{(unstable)} \\[6pt]
1 + d\,Ri, & Ri > 0 \quad \text{(stable)} \\[6pt]
1, & Ri = 0 \quad \text{(neutral)}
\end{cases}
\qquad r_a \leftarrow r_a\,f_{\mathrm{stab}}$$

$r_a$ may also be specified directly by the user, in which case the profile calculation and stability correction are skipped and only range clipping is applied.

### 2.8 Vapour Pressure and Thermodynamic Auxiliary Relations

Saturation vapour pressure follows Tetens (1930); the entire model consistently uses kPa:

$$e_s(T) = 0.6108\,\exp\!\Big(\frac{17.27\,T}{T + 237.3}\Big) \quad [\mathrm{kPa}]$$

Slope of the saturation vapour pressure curve:

$$\Delta(T) = \frac{4098\,e_s(T)}{(T + 237.3)^{2}} \quad [\mathrm{kPa/^{\circ}C}]$$

Actual vapour pressure and the surface vapour pressure deficit:

$$e_a = e_s(T_a)\,\frac{RH}{100}, \qquad D_g = \max\big(0,\ e_s(T_g) - e_a\big)$$

Psychrometric constant and air density (pressure $P$ in kPa; the model internally adopts the kPa unit system):

$$\gamma = 0.665\times10^{-3}\,P \quad [\mathrm{kPa/^{\circ}C}], \qquad \rho_a = \frac{P \times 1000}{R_d\,(T_a + 273.15)} \quad [\mathrm{kg/m^3}]$$

Temperature-dependent latent heat of vaporisation:

$$\lambda(T) = 2.501\times10^{6} - 2361\,T \quad [\mathrm{J/kg}]$$

Evapotranspiration conversion and reference evapotranspiration (FAO-56 grass reference surface, $r_a^{\mathrm{ref}} = 208/u$, $r_s^{\mathrm{ref}} = 70\ \mathrm{s/m}$):

$$ET = \frac{LE}{\lambda(T_a)}\times 3600 \quad [\mathrm{mm/h}], \qquad ET_{\mathrm{ref}} = \frac{1}{\lambda(T_a)}\,\frac{\Delta\,(R_n - G) + \rho_a c_p\,D_a\,/\,r_a^{\mathrm{ref}}}{\Delta + \gamma\,(1 + r_s^{\mathrm{ref}} / r_a^{\mathrm{ref}})}\times 3600 \quad [\mathrm{mm/h}]$$

where $D_a = \max(0,\ e_s(T_a) - e_a)$ and $\Delta$ is evaluated at air temperature.

---

## 3. Parameter Description

### 3.1 Soil Thermal Properties (`SoilThermalConfig`)

Parameter application order: the soil-type preset first writes the complete set of thermal properties; explicitly user-specified volumetric heat capacity, albedo, and emissivity then override the corresponding preset values. The model performs no further internal resetting, so user inputs always take effect.

| Symbol | Code field | Description | Unit | Default / source |
|---|---|---|---|---|
| $\lambda_s$ | `ThermalConductivity` | Soil thermal conductivity | $\mathrm{W/(m\,K)}$ | Soil-type preset |
| $\rho C$ | `VolumetricHeatCapacity` | Volumetric heat capacity | $\mathrm{MJ/(m^3\,K)}$ (internally $\times10^{6}$ to $\mathrm{J/(m^3\,K)}$) | Soil-type preset |
| $\alpha_d$ | `ThermalDiffusivity` | Thermal diffusivity | $\mathrm{m^2/s}$ | Soil-type preset |
| $\alpha_s$ | `SurfaceAlbedo` | Surface shortwave albedo | -- | Soil-type preset; user-overridable |
| $\varepsilon_s$ | `SurfaceEmissivity` | Surface longwave emissivity | -- | 0.95 |
| $d_1$ | `TopLayerDepth` | Top-layer thickness | $\mathrm{m}$ | 0.05 |
| $d_2$ | `DeepLayerDepth` | Deep-layer thickness | $\mathrm{m}$ | 0.5 |
| $LE_{\max}$ | `MaxLatentHeatFlux` | Physical upper bound of latent heat flux | $\mathrm{W/m^2}$ | 1000 |
| $N_{\mathrm{sub}}$ | `SubStepsPerHour` | Sub-steps per hour | -- | 10 |
| $\mathrm{tol}$ | `EnergyBalanceTolerance` | Convergence tolerance of the energy-balance iteration | $\mathrm{W/m^2}$ | 0.1 |
| -- | `MaxIterations` | Maximum iterations per sub-step | -- | 20 |
| $T_1(0)$ | `InitialSurfaceTemperature` | Initial top-layer temperature | $^{\circ}\mathrm{C}$ | Defaults to first-hour air temperature |
| $T_2(0)$ | `InitialDeepTemperature` | Initial deep-layer temperature | $^{\circ}\mathrm{C}$ | Defaults to annual mean or first-hour air temperature |

Soil-type thermal property presets (typical values, after Campbell (1985) and engineering heat-transfer literature):

| Soil type | $\lambda_s$ [W/(m·K)] | $\rho C$ [MJ/(m³·K)] | $\alpha_d$ [m²/s] | $\alpha_s$ | $\varepsilon_s$ |
|---|:---:|:---:|:---:|:---:|:---:|
| Dry sand | 0.3 | 1.3 | $0.23\times10^{-6}$ | 0.25 | 0.95 |
| Wet sand | 2.5 | 2.5 | $1.00\times10^{-6}$ | 0.20 | 0.95 |
| Dry clay | 0.5 | 1.4 | $0.36\times10^{-6}$ | 0.20 | 0.95 |
| Wet clay | 2.0 | 2.8 | $0.71\times10^{-6}$ | 0.15 | 0.95 |
| Asphalt concrete | 1.25 | 2.15 | $0.58\times10^{-6}$ | 0.15 | 0.95 |

Note: the properties directly entering the Force-Restore time integration are $\rho C$, $d_1$, and $d_2$; $\lambda_s$ and $\alpha_d$ are retained as reference attributes of the soil type.

### 3.2 Surface Aerodynamic Parameters (`SoilSurfaceConfig`)

| Symbol | Code field | Description | Unit | Default |
|---|---|---|---|---|
| $z$ | `WindMeasurementHeight` | Wind measurement height | $\mathrm{m}$ | 2.0 |
| $z_{0m}$ | `MomentumRoughnessLength` | Momentum roughness length | $\mathrm{m}$ | 0.001 |
| $z_{0h}$ | `ScalarRoughnessLength` | Scalar (heat/vapour) roughness length | $\mathrm{m}$ | $10^{-4}$ |
| $\kappa$ | `KarmanConstant` | Von Kármán constant | -- | 0.41 |
| $r_a$ | `AerodynamicResistance` | Directly specified resistance (active when $>0$) | $\mathrm{s/m}$ | $-1$ (inactive) |
| -- | `UseStabilityCorrection` | Enable stability correction | -- | false |
| $c,\ d$ | `StabilityC` / `StabilityD` | Louis correction coefficients | -- | 5.0 / 5.0 |
| $r_{a,\min}$ | `MinAerodynamicResistance` | Lower bound of resistance | $\mathrm{s/m}$ | 10 |
| $r_{a,\max}$ | `MaxAerodynamicResistance` | Upper bound of resistance | $\mathrm{s/m}$ | 500 |

### 3.3 Soil Moisture Parameters (`SoilMoistureConfig`)

| Symbol | Code field | Description | Unit | Default |
|---|---|---|---|---|
| -- | `BetaMethod` | Selection of the $\beta$ scheme | -- | Noilhan |
| $w_g$ | `SurfaceSoilMoisture` | Surface volumetric water content | $\mathrm{m^3/m^3}$ | 0.25 |
| $w_{sat}$ | `FieldCapacity` | Saturation / field capacity water content | $\mathrm{m^3/m^3}$ | 0.35 |
| $\beta_{\mathrm{user}}$ | `DirectBeta` | Directly specified $\beta$ | -- | 0.5 |
| -- | `SoilTextureIndex` | Texture index (1 = sand … 5 = clay) | -- | 3 |
| $n_\beta$ | `BetaExponent` | Power-law exponent | -- | 1.0 |
| $\beta_{\min}$ | `BetaMin` | Lower bound of $\beta$ | -- | 0.05 |
| $r_{s,\min}$ | `MinSoilResistance` | Wet-soil surface resistance | $\mathrm{s/m}$ | 50 |
| $r_{s,\max}$ | `MaxSoilResistance` | Dry-soil surface resistance | $\mathrm{s/m}$ | 500 |
| $a_s$ | `BetaSensitivityIndex` | Sensitivity index of resistance to $\beta$ | -- | 5.0 |
| $r_s$ | `SoilSurfaceResistance` | Directly specified soil resistance (active when $>0$) | $\mathrm{s/m}$ | $-1$ (inactive) |
| -- | `ForceWetSurface` / `ForcedWetBeta` | Forced wet surface and its $\beta$ | -- | false / 1.0 |

Texture parameters of the Kondo–Saigusa scheme:

| Texture index | Soil type | $a$ (threshold) | $b$ (steepness) |
|:---:|:---:|:---:|:---:|
| 1 | Sand | 0.10 | 4.0 |
| 2 | Loamy sand | 0.15 | 3.5 |
| 3 | Loam | 0.20 | 3.0 |
| 4 | Silt loam | 0.25 | 2.5 |
| 5 | Clay | 0.30 | 2.0 |

---

## 4. Numerical Implementation

### 4.1 Time Discretisation and Sub-stepping

Each EPW time step ($\Delta t_h$ hours) is divided equally into $N_{\mathrm{sub}} = 10$ sub-steps of length $\Delta t = 3600\,\Delta t_h / N_{\mathrm{sub}}$ seconds. The sub-stepping matches the thermal inertia of the top layer $\rho C\,d_1$ to the time scale of the hourly forcing, suppressing numerical oscillations of the explicit integration.

### 4.2 Top-Layer Temperature Iteration

Within each sub-step, $T_1$ is advanced by a fixed-point iteration: the surface flux ensemble (§2) is evaluated at the current guess $T_1^{\mathrm{guess}}$, and the Force-Restore equation yields $T_1^{\mathrm{new}}$. The convergence criterion is expressed as a heat-flux residual:

$$\mathrm{Res} = \big|T_1^{\mathrm{new}} - T_1^{\mathrm{guess}}\big|\,\frac{\rho C\, d_1}{\Delta t} \;<\; \max\big(\mathrm{tol},\ 10^{-6}\big) \quad [\mathrm{W/m^2}]$$

If not converged, the guess is updated with a relaxation factor of 0.5: $T_1^{\mathrm{guess}} \leftarrow 0.5\,(T_1^{\mathrm{guess}} + T_1^{\mathrm{new}})$; at most 20 iterations are performed per sub-step. This relaxation effectively damps the oscillations induced by the longwave feedback $\sigma T_g^4$.

### 4.3 Coupled Penman–Monteith / Ground-Heat-Flux Iteration

With the Penman–Monteith method, $LE$ depends on $G$ (through the available energy $R_n - G$), while $G$ is the energy-balance residual; the two are iterated within the sub-step, initialised from the previous sub-step value of $G$:

$$G^{\mathrm{new}} = R_n - H - LE^{(k)}, \qquad G^{(k+1)} = 0.5\,\big(G^{(k)} + G^{\mathrm{new}}\big)$$

The iteration converges when $|G^{\mathrm{new}} - G^{(k)}| < 1\ \mathrm{W/m^2}$, with at most 5 iterations.

### 4.4 Deep-Layer Update and Output Averaging

Once $T_1$ has converged within a sub-step, the deep-layer temperature is advanced explicitly:

$$T_2 \leftarrow T_2 + \Delta t\,\Big[\frac{G}{\rho C\, d_2} + \frac{2\pi}{\tau_2}\,(T_1 - T_2)\Big]$$

The converged fluxes of each sub-step ($R_n$, $H$, $LE$, $G$, $\beta$, $r_a$, $r_s$) are accumulated and divided by $N_{\mathrm{sub}}$, yielding averages over the whole EPW time step.

### 4.5 Initialisation

$$T_1(0) = \text{user value, defaulting to first-hour air temperature}; \qquad T_2(0) = \text{user value, defaulting to annual mean air temperature, then first-hour air temperature}$$

### 4.6 Stability and Bounds

- Wind speed is bounded below by $0.1\ \mathrm{m/s}$; $r_a$ is clipped to $[10,\ 500]\ \mathrm{s/m}$; $r_s$ is clipped to $[r_{s,\min},\ r_{s,\max}]$;
- $\beta$ is clipped to $[\beta_{\min},\ 1]$; $LE$ is non-negative and bounded by $LE_{\max}$;
- $\tau_2$ is clipped to $[\tau_1,\ 10\tau_1]$; $d_1$ and $d_2$ have a lower bound of $10^{-3}\ \mathrm{m}$;
- The convergence tolerance is floored at $10^{-6}\ \mathrm{W/m^2}$ to guard against pathological tolerances.

---

## 5. Input Data Chain and Preprocessing

### 5.1 Data Chain Overview

EPW hourly weather → preprocessing (unit conversion, missing-value fallback, override inputs) → surface-layer resistance and stability → surface energy-balance iteration → $T_1$ / $T_2$ advancement → outputs: $G$, surface temperature, sensible/latent heat, evapotranspiration.

### 5.2 EPW Weather Input

The model reads from EPW hourly records: dry-bulb temperature, relative humidity, atmospheric pressure, global horizontal irradiation (GHI), horizontal infrared radiation (downwelling longwave), and wind speed. GHI and horizontal infrared radiation are hourly accumulations ($\mathrm{Wh/m^2}$) and are converted to mean irradiances ($\mathrm{W/m^2}$) via $\Delta t_h$; pressure below $10\ \mathrm{kPa}$ is treated as missing and falls back to the standard sea-level pressure of $101.325\ \mathrm{kPa}$.

### 5.3 Wind-Speed Height Correction

EPW wind speed is treated as the 10 m reference value, converted to the measurement height $z$ using the neutral logarithmic profile of §2.7 (roughness length $z_{0m}$), and then substituted into the resistance formula. Override inputs for air temperature, relative humidity, wind speed, GHI, and downwelling longwave take effect at the preprocessing stage and follow the same computational path as the EPW fields. When air temperature is overridden, relative humidity should be overridden consistently to preserve physical consistency among temperature, humidity, and vapour pressure.

### 5.4 Model Outputs

Hourly outputs: surface temperature $T_1$, deep-layer temperature $T_2$, net radiation $R_n$, sensible heat $H$, latent heat $LE$, ground heat flux $G$ (the four satisfying the closure $R_n = H + LE + G$), moisture availability factor $\beta$, aerodynamic resistance $r_a$, soil surface resistance $r_s$, evapotranspiration $ET$, and the FAO-56 reference evapotranspiration $ET_{\mathrm{ref}}$.

---

## 6. Limitations and Applicability

1. **Lumped two-layer structure**: Force-Restore is a two-layer lumped parameterisation and cannot resolve the continuous temperature profile within the soil; applications requiring detailed profiles or multi-layer heat conduction should use a one-dimensional multi-layer soil model.
2. **Single-source assumption**: The Penman–Monteith formulation treats a single uniform surface (bare soil / uniform pavement); vegetated canopies, layered canopies, or composite surfaces require multi-layer or multi-source models.
3. **Soil moisture is externally prescribed**: $w_g$ does not evolve through a soil-water budget; rainfall, irrigation, and drying processes must be supplied externally as time series or constants.
4. **Longwave simplification**: The surface is treated as a grey body, and the influence of atmospheric emissivity is subsumed in the EPW downwelling longwave input; longwave redistribution caused by complex geometry (sky view factor, surrounding surfaces) is outside this module.
5. **Turbulence parameterisation**: The stability correction is a bulk parameterisation based on the bulk Richardson number (Louis 1979), with limited accuracy under strongly stable stratification, very low wind speeds, or very rough surfaces.
6. **Excluded processes**: Snow cover, soil freezing/thawing phase change, horizontal advection and lateral heat conduction, and vertical soil-water movement are not represented.
7. **Interpretation of numerical safeguards**: $LE_{\max}$ and the energy redistribution are numerical safeguards; when triggered, energy closure is preserved but the latent heat of that step is subject to an artificial bound, which should be considered when interpreting results.

---

## 7. References

1. Deardorff, J.W. (1978). Efficient prediction of ground surface temperature and moisture, with inclusion of a layer of vegetation. *Journal of Geophysical Research*, 83(C4), 1889–1903.
2. Noilhan, J. & Planton, S. (1989). A simple parameterization of land surface processes for meteorological models. *Monthly Weather Review*, 117, 536–549.
3. Allen, R.G., Pereira, L.S., Raes, D. & Smith, M. (1998). *Crop Evapotranspiration: Guidelines for Computing Crop Water Requirements*. FAO Irrigation and Drainage Paper 56, Rome, Italy.
4. Louis, J.F. (1979). A parametric model of vertical eddy fluxes in the atmosphere. *Boundary-Layer Meteorology*, 17, 187–202.
5. Kondo, J. & Saigusa, N. (1994). Modelling the evaporation from bare soil with a formula for vaporization in the soil pores. *Journal of the Meteorological Society of Japan*, 72(3), 413–420.
6. Tetens, O. (1930). Über einige meteorologische Begriffe. *Zeitschrift für Geophysik*, 6, 297–309.
7. Campbell, G.S. (1985). *Soil Physics with BASIC: Transport Models for Soil-Plant Systems*. Elsevier, Amsterdam.
