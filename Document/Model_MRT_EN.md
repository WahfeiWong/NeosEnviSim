# MRT (Mean Radiant Temperature) Model

> NeosEnviSim v1.9.7.7 · Model documentation · This document reflects the current code base only
> Core implementation: `Core/ThermalComfortCore/MRTmodel.cs`, `Core/ThermalComfortCore/HumanExposureModel.cs`, `Core/CommonCore/SPA.cs`, `Core/CommonCore/SolarGeometry.cs`, `Components/ThermalComfort/MeasureMrt.cs`

---

## 1. Overview

The Mean Radiant Temperature (MRT) is defined as the uniform surface temperature of an imaginary black enclosure in which the radiant heat exchange between the human body and the surrounding surfaces equals that in the actual non-uniform environment (ISO 7726:1998). Targeting **outdoor microclimates**, the module computes MRT at arbitrary receptor points under hourly weather forcing, accounting for shading by buildings, vegetation and translucent shading devices. Two complementary models are provided:

- **SolarCal model**: the engineering model recommended by ASHRAE Standard 55-2017, linearly superimposing the short-wave solar gain on a linearized long-wave departure (Arens et al. 2015).
- **RayMan model**: exact fourth-power (Stefan–Boltzmann) synthesis of long-wave radiation over full-sphere (4π) view factors, with physically meaningful normalised linearized components for diagnostics (Matzarakis et al. 2010).

In addition, the module provides **globe-thermometer MRT conversion** per ISO 7726:1998, converting measured globe temperature, air temperature and air velocity into MRT.

Data chain: EPW hourly weather → NREL SPA solar position → one-off 4π view-factor ray tracing per receptor → hourly MRT (with short/long-wave decomposition).

## 2. View-factor framework (4π five-component decomposition)

### 2.1 Definition and conservation

Directions around each receptor are sampled uniformly over the full sphere (4π) and partitioned into five **mutually exclusive** components:

| Component | Symbol | Meaning |
|:---:|:---:|:---|
| Sky view factor | $F_{\mathrm{sky}}$ (SVF) | Directions seeing the sky ($z>0$, unobstructed) |
| Ground view factor | $F_{\mathrm{grd}}$ (GVF) | Directions seeing the ground ($z<0$) |
| Opaque-obstacle view factor | $F_{\mathrm{opq}}$ (OVF) | Directions blocked by opaque objects (buildings etc.) |
| Tree view factor | $F_{\mathrm{tree}}$ (TVF) | Directions blocked by tree-detail meshes |
| Translucent view factor | $F_{\mathrm{trans}}$ (TRVF) | Directions blocked by translucent shading meshes |

Conservation:

$$F_{\mathrm{sky}} + F_{\mathrm{grd}} + F_{\mathrm{opq}} + F_{\mathrm{tree}} + F_{\mathrm{trans}} = 1$$

Under open sky $F_{\mathrm{sky}} = 0.5$ (full-sphere normalisation); the body's geometric share of the upper hemisphere is **already embedded in this convention**, hence **no additional 0.5 factor** is applied to diffuse and ground-reflected terms. (The $\tfrac12 f f_{\mathrm{svv}}$ of ASHRAE 55 App C uses the hemisphere-normalised $f_{\mathrm{svv}}$ (open = 1), with $F_{\mathrm{sky}}(4\pi) = f_{\mathrm{svv}}/2$; the two conventions are equivalent.)

### 2.2 Sampling and classification

- **Sampling**: equal-area uniform sampling over the sphere (`GenerateSphereDirections`); every direction is ray-tested. Horizon directions are assigned to the sky for $z \geq 0$ and to the ground otherwise — **no horizon dead zone** — so the five components sum to exactly one.
- **Classification priority**: opaque > tree detail > translucent. A direction hit by multiple obstacle classes is assigned to the highest-priority class; the DNI transmittance multiplies over classes (§3.2).
- **Canopy path length**: each canopy mesh is intersected independently and the in-canopy path is accumulated from entry/exit intersections along the ray; when the ray origin lies inside a canopy the path starts at the origin, preventing inter-tree air gaps from being miscounted.

## 3. Short-wave radiation model

### 3.1 Body short-wave irradiance

The short-wave irradiance received by the body consists of direct, diffuse and ground-reflected parts (shared by both models):

$$E_{\mathrm{sw}} = \underbrace{f_{\mathrm{DNI}} \cdot f_p(\gamma) \cdot I_{\mathrm{DN}}}_{\text{direct}} + \underbrace{I_{\mathrm{DH}}\left( F_{\mathrm{sky}} + F_{\mathrm{tree}} \tau_t + F_{\mathrm{trans}} \tau \right)}_{\text{diffuse}} + \underbrace{F_{\mathrm{grd}} \rho_g I_{\mathrm{GH}}}_{\text{ground-reflected}}$$

where $\tau_t = \exp(-k_c \cdot \mathrm{LAD} \cdot l)$ is the Beer–Lambert canopy transmittance, $k_c$ the extinction coefficient (default 0.5), $\mathrm{LAD}$ the leaf area density [m²/m³], $l$ the characteristic canopy thickness [m], and $\tau$ the translucent material transmittance. Opaque directions contribute no diffuse radiation.

**Solar projection factor** (standing body, solar altitude $\gamma$):

$$f_p(\gamma) = 0.308 \cos\gamma \left( 0.998 - \frac{\gamma^2}{50000} \right), \quad \gamma \in [0^\circ, 90^\circ]$$

### 3.2 DNI exposure factor

Direct normal irradiance is transmitted class by class along the solar ray:

$$f_{\mathrm{DNI}} = \prod_{\text{hits } i} \tau_i, \quad \tau_i = \begin{cases} 0 & \text{opaque (incl. PV arrays)} \\ \exp(-k_c \cdot \mathrm{LAD} \cdot l_i) & \text{tree canopy} \\ \tau & \text{translucent} \end{cases}$$

Transmittances multiply over serial hits; without an ObstacleSet input $f_{\mathrm{DNI}} = 1$.

## 4. SolarCal model (ASHRAE 55)

Short-wave MRT increment (equivalent form of Arens et al. 2015, Eq. 6–7; the posture efficiency factor $f$ cancels between ERF and $\Delta T$ and therefore does not affect the numerical result):

$$\Delta T_{\mathrm{sw}} = \frac{E_{\mathrm{sw}} \cdot (\alpha/\varepsilon)}{f \cdot h_r}$$

with body short-wave absorptivity $\alpha$ (default 0.7), long-wave emissivity $\varepsilon$ (default 0.95), radiative heat transfer coefficient $h_r$ [W/(m²·K)], and posture efficiency $f$ (0.725 standing / 0.696 seated).

The long-wave increment is linearly superimposed over the five surface classes (first-order expansion of $T^4$ about $T_a$, linearization coefficient $c_{\mathrm{lw}} = 1$):

$$\Delta T_{\mathrm{lw}} = c_{\mathrm{lw}} \sum_{i} F_i \left( T_i - T_a \right), \quad i \in \{\mathrm{sky}, \mathrm{grd}, \mathrm{opq}, \mathrm{tree}, \mathrm{trans}\}$$

Final result:

$$T_{\mathrm{MRT}} = T_a + \Delta T_{\mathrm{sw}} + \Delta T_{\mathrm{lw}}$$

## 5. RayMan model

Long-wave radiation is synthesised **exactly in fourth powers** (Stefan–Boltzmann):

$$T_{\mathrm{MRT}}^4 = \sum_i F_i T_{\mathrm{eff},i}^4 + \frac{\alpha}{\varepsilon} \frac{E_{\mathrm{sw}}}{\sigma}$$

with per-component **equivalent blackbody temperatures** $T_{\mathrm{eff},i}$:

- Sky: inverted from the measured downwelling long-wave irradiance, $T_{\mathrm{sky}} = (I_{\mathrm{IR}}/\sigma)^{0.25}$ (the EPW horizontal infrared is a measured quantity whose emissivity effect is already embedded — it is **not divided by a sky emissivity**), clamped to [200, 340] K; missing values fall back to a clear-sky estimate $T_a - 15$ K.
- Surfaces (ground/opaque/tree/translucent): $\varepsilon \sigma T^4 = \sigma T_{\mathrm{eff}}^4 \Rightarrow T_{\mathrm{eff}} = \varepsilon^{1/4} (T + 273.15)$.

For physically meaningful component diagnostics, the linearized departures $dT_i = F_i(T_{\mathrm{eff},i} - T_a)$ are rescaled by a factor $s$ so that their sum exactly equals the longwave-only fourth-power solution:

$$s = \frac{\left( \sum_i F_i T_{\mathrm{eff},i}^4 \right)^{1/4} - 273.15 - T_a}{\sum_i F_i (T_{\mathrm{eff},i} - T_a)}, \qquad \Delta T_{\mathrm{lw},i} = s \cdot F_i (T_{\mathrm{eff},i} - T_a)$$

The short-wave component is the residual $\Delta T_{\mathrm{sw}} = T_{\mathrm{MRT}} - T_a - \Delta T_{\mathrm{lw}}$, containing only the short-wave nonlinearity and any total-MRT clamp correction — night-time long-wave nonlinearity is no longer aliased into it.

## 6. Globe-thermometer MRT conversion (ISO 7726:1998)

The equilibrium temperature of a black globe is governed by both radiative and convective exchange. MRT is inverted from globe temperature $T_g$, air temperature $T_a$ and air velocity $v$:

$$T_{\mathrm{MRT}}^4 = (T_g + 273.15)^4 + \frac{h_{\mathrm{cg}}}{\varepsilon_g \sigma} (T_g - T_a)$$

with the convective coefficient $h_{\mathrm{cg}}$ [W/(m²·K)] selected by the wind-speed threshold $v_{\mathrm{th}}$ (default 0.3 m/s):

$$h_{\mathrm{cg}} = \begin{cases} 1.4 \left( \dfrac{|T_g - T_a|}{D} \right)^{0.25} & v < v_{\mathrm{th}} \quad \text{(natural convection, B.3)} \\[8pt] 6.3 \dfrac{v^{0.6}}{D^{0.4}} & v \geq v_{\mathrm{th}} \quad \text{(forced convection, B.4)} \end{cases}$$

$D$ is the globe diameter (standard 0.15 m) and $\varepsilon_g$ the globe emissivity (standard 0.95). A non-positive $T_{\mathrm{MRT}}^4$ (physically impossible) flags inputs beyond the empirical formula's valid range.

## 7. Parameters

| Symbol | Meaning | Unit | Value / source |
|:---:|:---|:---:|:---|
| $\alpha$ | Body short-wave absorptivity | — | 0.7 (Arens et al. 2015) |
| $\varepsilon$ | Body long-wave emissivity | — | 0.95 |
| $h_r$ | Radiative heat transfer coefficient | W/(m²·K) | 5.1 default (ASHRAE 55) |
| $f$ | Posture efficiency factor | — | 0.725 (standing) / 0.696 (seated) |
| $\rho_g$ | Ground short-wave reflectance | — | 0.2 default, configurable |
| $c_{\mathrm{lw}}$ | Long-wave linearization coefficient | — | 1.0 (exact first-order $T^4$ expansion) |
| $k_c$ | Canopy extinction coefficient | — | 0.5 (Beer–Lambert, unified) |
| LAD | Leaf area density | m²/m³ | 1.0 default, configurable |
| $\tau$ | Translucent transmittance | — | 0.05 default, configurable |
| $\sigma$ | Stefan–Boltzmann constant | W/(m²·K⁴) | 5.67×10⁻⁸ |
| $\varepsilon_g$ | Globe emissivity | — | 0.95 (ISO 7726) |
| $D$ | Globe diameter | m | 0.15 (ISO 7726) |
| $v_{\mathrm{th}}$ | Convection-regime wind threshold | m/s | 0.3 |

## 8. Implementation and data chain

1. **Pre-processing**: a one-off 4π ray tracing per receptor yields the five view factors and the DNI exposure factor; the canopy characteristic thickness is computed once outside the hourly loop (`canopyThicknessOverride`).
2. **Hourly loop**: EPW hourly weather (air temperature, DNI, DHI, GHI, downwelling IR) → NREL SPA solar position (VSOP87 periodic terms with B and C in radians; validated against the J2000 and 2003-10-17 epoch anchors) → MRT and short/long-wave decomposition per model → hourly series and spatial distributions.
3. **Input hygiene**: non-negative cleaning of DNI/DHI/GHI; clear-sky fallback for missing IR; sky temperature clamped to [200, 340] K; MRT clamped to [−60, 90] °C.
4. **Performance**: view factors and sampling counts (`NExp`, `SVF_N`) are configurable; receptors are independent and computed in parallel.

## 9. Applicability and limitations

- SolarCal suits fast engineering assessment; RayMan suits research requiring accurate long-wave anisotropy. Both share the same obstruction and view-factor framework, keeping results consistent.
- A uniform air-temperature field is assumed; unprovided surface temperatures fall back to air temperature (a conservative proxy that underestimates departures under strong sun or night-time radiative cooling).
- Tree shading relies on the paired input of tree-detail meshes and simplified canopy volumes; providing detail meshes alone approximates to no attenuation of direct/diffuse radiation (an input-usage convention).
- EPW support is restricted to hourly records (8760/8784, RecordsPerHour = 1) by design.

## 10. References

1. ASHRAE Standard 55-2017. *Thermal Environmental Conditions for Human Occupancy*. ASHRAE.
2. Arens, E., Hoyt, T., Zhou, X., Huang, L., Zhang, H., Schiavon, S. (2015). Modeling the comfort effects of short-wave solar radiation indoors. *Building and Environment*, 88, 3–9.
3. Matzarakis, A., Rutz, F., Mayer, H. (2010). Modelling radiation fluxes in simple and complex environments: basics of the RayMan model. *International Journal of Biometeorology*, 54, 131–139.
4. ISO 7726:1998. *Ergonomics of the thermal environment — Instruments for measuring physical quantities*.
5. Thorsson, S., Lindberg, F., Eliasson, I., Holmer, B. (2007). Different methods for estimating the mean radiant temperature in an outdoor urban setting. *International Journal of Climatology*, 27, 1983–1993.
6. Reda, I., Andreas, A. (2004/2008). *Solar Position Algorithm for Solar Radiation Applications*. NREL Report TP-560-34302.
7. Kubaha, K., Fiala, D., Toftum, J., Taki, A.H. (2004). Human projected area factors for detailed direct and diffuse solar radiation analysis. *International Journal of Biometeorology*, 49, 113–129.
