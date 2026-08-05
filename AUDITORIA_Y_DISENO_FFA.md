# Auditoría y diseño técnico preliminar — Arena FPS FFA

Fecha de auditoría: 23 de julio de 2026  
Última revisión de diseño: 24 de julio de 2026  
Proyecto revisado: `C:\Users\Usuario\Documents\PRODUCCIONES\NuevoJuegoMultiplayer`  
Versión de Unity: `6000.4.6f1`

## 1. Alcance de este documento

Este documento tiene dos objetivos:

1. Dejar expresado con precisión qué juego se quiere construir.
2. Comparar ese objetivo con el estado actual del proyecto derivado de la plantilla Multiplayer FPS de Unity.

No es todavía un desglose de tareas y no propone modificar el proyecto en masa. La división en bloques pequeños debe hacerse después de confirmar las decisiones abiertas del final.

La auditoría fue estática: se revisaron código, prefabs, escenas, datos, UI, configuración y cambios recientes del repositorio. No se modificó gameplay ni se ejecutaron pruebas multicliente durante esta etapa.

## 2. Resumen ejecutivo

El proyecto ya contiene una base multijugador considerable: conexión directa por IP y puerto, mundos cliente/servidor con NetCode for Entities, movimiento predicho, daño autoritativo, respawn, leaderboard, límite de tiempo y un prototipo heredado de proyectiles replicados. No conviene reemplazar la base de red, aunque el prototipo de proyectiles queda fuera del juego objetivo.

Sin embargo, el modelo de juego actual todavía es el de la plantilla:

- El jugador elige entre dos “clases”, que en realidad son dos prefabs distintos con armas y hasta velocidades diferentes.
- El armamento está unido al prefab del personaje.
- Solo hay dos armas: un rifle hitscan y una “escopeta” que dispara un único proyectil.
- La munición funciona como cargador y se rellena mediante recarga.
- No existe arsenal por slots, cambio de arma real, pickups de armas, pickups de salud ni armas soltadas al morir.
- `Shift` activa sprint y el dash se detecta mediante doble pulsación de movimiento.
- La duración de partida está fijada en el prefab del leaderboard y no puede elegirla el host.

Las personalizaciones recientes sí implementaron o mejoraron:

- Doble salto.
- Dash cardinal con una carga aérea.
- Gravedad con velocidad terminal alta en datos, aunque la caída larga todavía presenta una detención brusca observable y requiere corrección.
- Plataforma de impulso vertical.
- Zona de muerte.
- Respawn automático.
- Reloj de partida, kills/deaths, resultado y congelamiento al finalizar.

La dirección técnica recomendada es conservar NetCode, la predicción, `CharacterController` como primera opción y UI Toolkit, pero desacoplar progresivamente cuatro conceptos que hoy están mezclados:

1. Personaje y cosmética.
2. Personaje y arma equipada.
3. Munición total y cargador/recarga.
4. Configuración de partida y prefab fijo.

## 3. Arquitectura actual relevante

### 3.1 Red y simulación

El proyecto usa una arquitectura híbrida:

- Unity NetCode for Entities `1.13.0`.
- Entidades ghost para estado replicado.
- Un mundo de servidor y uno de cliente.
- Inputs enviados como `ICommandData`.
- Predicción local del jugador y reconciliación con el servidor.
- `GhostBridge` para vincular entidades con GameObjects, animadores, cámara, audio y física de Unity.

El movimiento y parte del disparo se procesan tanto en:

- `PlayerPredictionSystem.cs`, para la predicción del cliente.
- `ServerPlayerMovementSystem.cs`, como autoridad del servidor.

Esta duplicación es intencional, pero vuelve riesgoso cambiar solo uno de los dos lados. Toda mecánica predicha debe producir el mismo resultado con el mismo input en cliente y servidor.

`FirstPersonController.ControllerState` forma parte del estado replicado/predicho. El propio archivo advierte que agregar o cambiar campos puede romper la serialización de red. Esto justifica trabajar en bloques pequeños y probar cada modificación con, como mínimo, host y un cliente.

### 3.2 Escenas y prefabs

La estructura principal contiene:

- `MainMenu.unity`.
- `GameScene.unity`.
- `ServerScene.unity`.
- `Persistents.unity`.
- `GameResourcesSubScene.unity`.
- `SpawnPointsSubScene.unity`.

La subescena de spawn contiene cinco `SpawnPointAuthoring`. El algoritmo actual mezcla aleatoriamente los puntos y prefiere uno que no tenga un jugador de servidor dentro de un radio de 2 metros.

En `GameScene` hay actualmente una instancia del prefab de plataforma de impulso y una instancia del prefab de zona de muerte.

### 3.3 UI

La UI actual es UI Toolkit en runtime, no un Canvas tradicional:

- UXML define la jerarquía visual.
- USS define estilos.
- Los scripts obtienen elementos por su atributo `name`.
- `GameSettings` y `ConnectionSettings` exponen datos para binding.
- `UI.prefab` reúne varios `UIDocument`, uno por pantalla o capa.

El menú, HUD, leaderboard, pausa, respawn, carga y pantallas de conexión ya dependen de este sistema.

## 4. Estado actual frente al juego objetivo

| Sistema | Estado actual verificado | Objetivo | Evaluación |
|---|---|---|---|
| Modo de juego | FFA con kills/deaths y resultado por mayor cantidad de kills | FFA cronometrado; gana el mayor puntaje (`kills - accidentes`) | Parcialmente alineado |
| Duración | 300 segundos serializados en `Leaderboard.prefab` | Host elige 2, 5 o 10 minutos | Falta configuración y propagación |
| Fin de partida | Congela input, movimiento, combate y respawn; muestra victoria/derrota | Resultado personal, scoreboard permanente, salida y votación de rematch | Parcial; falta flujo posterior |
| Empates | Todos los jugadores con el máximo de kills reciben victoria | Empate para todos los jugadores igualados en el mayor puntaje; sin overtime | Contradice el objetivo |
| Spawn | Cinco puntos; selección aleatoria con chequeo de ocupación | Spawnpoints manuales, inicialmente sistema actual | Alineado para la primera etapa |
| Respawn | Automático después de 5 segundos | Reaparecer solo con pistola | Parcial; hoy recupera la clase elegida |
| Clases | Rifle o Shotgun, con prefab, arma y velocidades diferentes | Todos los jugadores iguales | Contradice el objetivo |
| Nombre | Campo persistido y enviado al servidor | Mantener identidad del jugador | Alineado |
| Cosmética | No hay selección cosmética separada | Skin o color sin efectos de gameplay | No existe |
| Movimiento base | Caminar y sprintar | Movimiento único sin sprint | Sprint debe desaparecer |
| Salto | Salto y un doble salto | Salto y un salto extra aéreo | Alineado |
| Dash | Doble tap cardinal; una carga aérea; impulso vertical | `Shift` + dirección 8-way, con pequeño buffer entre ambas entradas | Parcial |
| Caída | Gravedad `-16` y terminal `-250`, pero una caída larga puede frenarse bruscamente | Aceleración continua hasta un límite, apta para grandes alturas | Fallo reproducible; requiere diagnóstico y corrección |
| Plataforma de impulso | Solo velocidad vertical; valor actual 30 | Dirección/ángulo y potencia configurables | Parcial |
| Arma inicial | Rifle o “Shotgun” según clase | Pistola en slot 1 para todos | Contradice el objetivo |
| Cambio de arma | No existe | Slots fijos habilitados al recoger armas | No existe |
| Munición | Cargador por arma, `R` para recargar y autorrecarga al vaciar | Munición total sin recarga | Contradice el objetivo |
| Rifle | Hitscan autoritativo | Arma de disparo instantáneo | Base reutilizable |
| Escopeta | Un proyectil único | Varios impactos dispersos en un disparo | No implementada como escopeta |
| Proyectiles especiales | Ghosts, predicción visual, daño directo y AoE prototípicos | Fuera de alcance; ningún arma final usa proyectiles | Herencia a auditar y retirar después de estabilizar hitscan |
| Pickups de armas | No existen | Pickups por colisión con respawn | No existe |
| Arma soltada | No existe | Pickup dinámico con arma y munición restante | No existe |
| Packs de salud | No existen | Curación limitada por vida máxima | No existe |
| HUD | Vida, cargador/recarga, retícula, tiempo y score | Vida, munición total, arma/slot, tiempo, puntos y scoreboard | Parcial |

## 5. Especificación de juego normalizada

Las subsecciones siguientes separan requisitos confirmados de decisiones recomendadas todavía ajustables.

### 5.1 Bucle de partida

#### Requisitos confirmados

- El modo es free-for-all.
- La partida tiene un tiempo máximo.
- Gana quien tenga más puntos al finalizar.
- `Puntos = Kills - Accidentes`.
- `Kills` cuenta eliminaciones acreditadas contra otros jugadores.
- `Accidentes` cuenta muertes ambientales o suicidios sin atacante acreditado.
- El host elige antes de crear la partida entre 2, 5 o 10 minutos.
- Los jugadores pueden morir y reaparecer mientras la partida siga activa.
- No existe overtime.

#### Modelo técnico recomendado

La partida debe tener una configuración inmutable creada por el host y validada por el servidor:

- `DurationSeconds`: solamente `120`, `300` o `600`.
- `RespawnDelaySeconds`: valor de servidor configurable; 5 segundos como valor inicial.
- `MaxPlayers`: objetivo validado de 4 y límite de arquitectura de 8.
- Futuramente podrían agregarse mapa u otras reglas, sin mezclarlas con preferencias locales del cliente.

El servidor debe ser la única autoridad sobre:

- Momento de inicio.
- Tiempo restante.
- Fase de partida.
- Scores.
- Momento de finalización.
- Resultado.
- Votos y cuenta regresiva de rematch.

Las fases mínimas pueden ser:

1. `WaitingForPlayers`: escenas cargadas, reloj detenido.
2. `Running`: jugadores activos y reloj corriendo.
3. `Finished`: resultado congelado; sin movimiento, disparos, daño, pickups ni respawns. Puede durar indefinidamente.
4. `Restarting`: reinicio autoritativo de reloj, scores, jugadores y objetos de partida antes de volver a `Running`.

La duración no debe leerse directamente de un prefab en cada cliente. Debe existir un estado de partida de servidor replicado a todos. El host puede elegir el valor en UI, pero el servidor debe validarlo antes de iniciar.

#### Resultado

El ganador se determina solo por puntos. Kills, accidentes u otras estadísticas no desempatan silenciosamente.

Si una sola persona posee el mayor puntaje, recibe `Victoria` y las demás `Derrota`. Si dos o más jugadores comparten el mayor puntaje, todos ellos reciben `Empate`; los jugadores por debajo reciben `Derrota`. No hay overtime.

Al finalizar se recomienda mostrar:

- Victoria, derrota o empate.
- Puntos, kills y accidentes del jugador.
- Clasificación final completa.
- Scoreboard permanente con nombre, puntos, kills y accidentes.
- Botón explícito `Salir al menú`.
- Toggle `Rematch`.

Durante la partida, el scoreboard se muestra mientras se mantiene `Tab`. Al finalizar queda visible permanentemente debajo del resultado personal.

El rematch ocurre dentro de la misma sesión, sin obligar a reconectar:

- Cada jugador conectado puede activar o cancelar su voto.
- El umbral es `max(2, ceil(0.51 × jugadores elegibles conectados))`.
- Al alcanzar el umbral comienza una cuenta regresiva de 10 segundos.
- Si antes de terminar la cuenta el total cae por debajo del umbral, la cuenta se cancela.
- Si alguien abandona, servidor recalcula jugadores elegibles, umbral y estado de la cuenta.
- Al completarse, servidor inicia una partida limpia con la misma configuración.
- Los jugadores pueden permanecer indefinidamente en resultados si el umbral no se alcanza.

El mínimo jugable es 2. La implementación no debe codificar reglas exclusivas para duelos: se validará primero con 2 jugadores, luego con 4 como objetivo ideal y finalmente con hasta 8 como techo, siempre que las pruebas de carga manuales no revelen una reestructuración desproporcionada.

### 5.2 Ciclo de vida del jugador

#### Al aparecer

Cada jugador debe comenzar con:

- Vida máxima.
- Solo la pistola desbloqueada.
- Pistola equipada.
- Munición inicial configurada para la pistola.
- Una carga de doble salto disponible después de abandonar el suelo.
- Una carga de dash disponible.

No debe conservarse ninguna arma, munición ni estado de recarga de una vida anterior.

#### Al morir

El servidor debe resolver, en este orden lógico:

1. Confirmar la muerte y atribuirla al atacante o al entorno.
2. Congelar el arsenal de esa vida.
3. Crear, si corresponde, el pickup del arma actualmente equipada con su munición restante.
4. Actualizar puntos, kills y accidentes.
5. Destruir o desactivar la entidad del jugador.
6. Iniciar el tiempo de respawn.
7. Crear un jugador nuevo con el estado inicial limpio.

El delay actual es de 5 segundos. Debe convertirse en un único valor de configuración del servidor compartido con la UI, en lugar de mantener dos constantes independientes.

#### Muertes ambientales

La zona de muerte actual resta una kill, lo que destruye el conteo histórico real. El modelo nuevo debe registrar por separado:

- Muerte causada por otro jugador: el atacante suma 1 `Kill`; el jugador muerto no suma `Accidente`.
- Muerte ambiental o suicidio sin atacante acreditado: el jugador muerto suma 1 `Accidente`.
- `Puntos` siempre se calcula como `Kills - Accidentes`.

Una futura regla de atribución al último atacante puede añadirse como mecánica independiente. No forma parte de la primera versión.

### 5.3 Movimiento

#### Movimiento base

- El jugador puede moverse en las cuatro direcciones y combinar ejes.
- No existe sprint.
- Debe haber una sola velocidad base de movimiento para todos los jugadores.
- La cosmética o el arma equipada no pueden cambiar velocidad, gravedad, collider ni capacidades.

Hoy los prefabs no cumplen esto: ambos caminan a 6, pero el prefab Rifle tiene sprint 10 y el prefab Shotgun sprint 12.

#### Salto y doble salto

- El primer salto solo se ejecuta desde suelo válido.
- En el aire existe un único salto adicional.
- El doble salto fija una nueva velocidad vertical ascendente; por lo tanto cancela cualquier velocidad de caída.
- La carga aérea se recupera al volver a tocar suelo válido.
- El doble salto no debe depender del arma ni de la skin.

El código actual ya sigue este modelo de forma general.

#### Dash

- La entrada será `Shift`; el sprint desaparece.
- El dash puede usarse en suelo o en aire.
- Produce un impulso en una de ocho direcciones relativas a la orientación de la cámara: cuatro cardinales y cuatro diagonales.
- Las diagonales deben normalizarse para no recorrer más distancia que una dirección cardinal.
- La dirección queda fijada al comenzar y no puede corregirse durante el impulso.
- Otorga un impulso vertical leve.
- Si el jugador estaba cayendo, cancela la velocidad descendente y garantiza al menos la velocidad vertical configurada para dash.
- Solo existe una carga; se recupera al tocar suelo válido.

El input acepta ambos órdenes humanos:

- Dirección ya mantenida y luego `Shift`: ejecutar con la dirección actual.
- `Shift` y luego dirección: conservar una solicitud durante un buffer corto configurable.
- Cuando solo se registró un eje, esperar durante ese buffer la posible segunda tecla que forme diagonal.
- Al vencer el buffer, ejecutar con la mejor dirección válida reunida; si no existe ninguna, cancelar la solicitud sin gastar carga.

El dash debe ser un evento de flanco —una activación por pulsación—, no una acción que se repita cada tick mientras `Shift` está mantenido. El estado del buffer debe ser determinista y compatible con predicción/reconciliación; su duración es tuning, no una constante escondida.

#### Gravedad y caída

- Mientras el jugador esté en el aire, la velocidad vertical debe disminuir de forma monótona por la gravedad.
- La caída se limita con una velocidad terminal negativa configurable.
- No debe existir una corrección que lleve la velocidad a cero en mitad de una caída.
- Salto, doble salto, dash y plataforma de impulso son las únicas mecánicas descritas que pueden reemplazar o cancelar la velocidad de caída.
- No se define daño por caída en esta versión.

La implementación actual de `AccumulateGravity` sí suma gravedad y aplica un clamp contra la velocidad terminal. Sin embargo, eso no demuestra que el sistema completo mantenga el estado `Falling`. La revisión encontró dos hipótesis concretas que deben instrumentarse antes de alterar el controlador:

1. `UpdateGround` lanza una esfera de radio equivalente al radio completo del `CharacterController` desde la zona de los pies y acepta el mejor hit sin exigir una normal mínima de suelo. Una pared, borde o geometría cercana puede clasificarse como suelo. Si el estado pasa de `Falling` a `Standing`, la velocidad vertical vuelve al valor de apoyo (`StandingFallSpeed`, actualmente `-3.75`), lo que se percibe como un freno repentino.
2. Los pasos consideran que el jugador se movió cuando su posición X/Z no es exactamente igual a la posición anterior. El jitter mínimo de predicción, reconciliación o contacto puede mantener esa condición verdadera después de aterrizar y disparar pasos cada 0.5 segundos hasta que saltar cambie el estado.

Son problemas posiblemente relacionados por una mala clasificación de suelo, pero deben corregirse por separado: primero telemetría de estado/velocidad/contactos, luego audio de locomoción y luego detección de suelo.

`CharacterController` sigue siendo una opción apropiada para este arena FPS: Unity lo orienta a controles FPS/TPS no gobernados por fuerzas de `Rigidbody`, y `Move` espera que el juego aplique su propia gravedad. Cambiar a `Rigidbody` introduciría un modelo físico y una migración grande de predicción de red sin atacar todavía las causas encontradas.

La decisión inicial es conservarlo y revisar:

- Uso de `CollisionFlags.Below` devuelto por `Move`.
- Forma, origen, distancia, capas y normal mínima del ground probe.
- Tratamiento separado de suelo caminable, pared y techo.
- `center`, `radius`, `height`, `skinWidth`, `stepOffset` y la duplicación actual de `GroundedOffset`.
- Transiciones `Standing/Falling/Jumping/Land`.
- Ejecución de audio únicamente en simulación/presentación apropiada, con umbral de velocidad horizontal en lugar de igualdad exacta.

Solo si, después de esta corrección aislada, persisten fallos fundamentales a alta velocidad, se abrirá una tarea de comparación/prototipo entre el controlador clásico, el paquete ECS `Unity.CharacterController` o una solución cinemática especializada. No se migrará en el mismo bloque que corrige la caída.

Los valores serializados actuales (`Gravity = -16`, `TerminalVelocity = -250`) deben considerarse tuning provisional, no reglas finales.

### 5.4 Plataformas de impulso

Una plataforma debe definir por separado:

- Dirección de lanzamiento.
- Potencia o velocidad de lanzamiento.
- Volumen de activación.
- Feedback visual y sonoro.

La interfaz de autoría recomendada es un transform hijo visible como flecha. Su rotación representa la dirección local y un campo numérico representa la potencia. Es más fácil de configurar en escena que tres ángulos numéricos.

Al activarse:

- Se reemplaza la caída actual.
- Se aplica una velocidad completa 3D, no solo `JumpFallSpeed`.
- La misma operación debe ser determinista en predicción cliente y servidor.
- No debe activarse varias veces mientras el jugador continúe dentro del mismo trigger.

La plataforma recarga explícitamente las cargas de doble salto y dash al lanzar. Esta es una excepción de diseño deliberada a la regla de recarga por suelo: permite encadenar rutas aéreas y su potencia se regula mediante placement y tuning de cada plataforma.

La implementación actual ya reinicia ambas cargas, pero solo aplica velocidad vertical. Debe conservar la recarga y generalizar el lanzamiento a una velocidad 3D configurable.

### 5.5 Arsenal por slots

Aunque desde la perspectiva del jugador no sea un inventario tradicional, internamente hace falta un estado de arsenal.

#### Reglas confirmadas

- Cada arma ocupa un slot fijo.
- El contrato admite como máximo diez slots numéricos: las teclas `1`–`9` seleccionan los slots equivalentes y `0` representa el slot 10.
- La cantidad de slots activos es una configuración de 1 a 10 independiente de la capacidad máxima. Puede limitarse, por ejemplo, a cinco armas sin rehacer input ni netcode.
- El slot 1 corresponde a la pistola inicial.
- Recoger por primera vez un arma desbloquea su slot, concede munición inicial y la equipa automáticamente.
- Recoger de nuevo un arma ya desbloqueada suma munición.
- Pulsar el número de un slot desbloqueado equipa esa arma.
- Pulsar un slot no desbloqueado no hace nada.
- El jugador no puede soltar armas manualmente.
- Puede tener todas las armas desbloqueadas a la vez.
- Al morir pierde todas y reaparece solo con la pistola.
- Solo existe disparo primario.
- No existe recarga.

#### Estado conceptual recomendado

El estado replicado del jugador debe distinguir:

- `EquippedWeaponId`.
- Qué slots están desbloqueados.
- Munición total de cada arma desbloqueada.

Una representación compatible con ECS sería un buffer por jugador con entradas conceptuales:

```text
OwnedWeaponState
  WeaponId
  Slot
  Ammo
```

No es necesario que el jugador vea esto como una mochila. Es simplemente la fuente de verdad necesaria para seis o más slots.

El estado actual —un único `EquippedWeaponID` y un único `CurrentAmmo`— no puede representar el arsenal deseado.

#### Definición de arma

Cada arma debería declarar como datos, no como condicionales dispersos:

- ID estable.
- Slot estable.
- Nombre.
- Modelo de primera y tercera persona.
- Modelo de pickup.
- Tipo de disparo.
- Comportamiento de gatillo: semiautomático o automático.
- Daño.
- Cadencia expresada en disparos por segundo o intervalo en segundos.
- Alcance.
- Munición obtenida al desbloquear.
- Munición obtenida al repetir pickup.
- Munición máxima.
- VFX, SFX, retícula y animaciones.
- Datos específicos de dispersión para la escopeta cuando corresponda.

Desde el 5 de agosto de 2026, la cadencia se expresa únicamente mediante `FireIntervalSeconds`; el campo heredado `CooldownInMs` y sus consumidores fueron retirados.

#### Munición

La munición es una reserva total:

- Cada disparo consume la cantidad definida, normalmente 1.
- No existe cargador.
- No existe reserva separada.
- No existe input, estado, timer, animación, sonido ni texto de recarga.
- Con munición 0, el arma no dispara; el jugador puede cambiar a otra.

La propuesta base es que un pickup repetido sume munición hasta un máximo por arma. Si ya está en el máximo y el arma ya está desbloqueada, no se consume el pickup.

#### Cambio de arma

El input debe enviar una solicitud de slot discreta, no una referencia a un GameObject. El servidor valida que el slot esté desbloqueado y actualiza el arma equipada.

El cliente propietario puede anticipar el cambio visual, pero el estado definitivo pertenece al servidor.

El personaje debería ser un único prefab de gameplay. Las armas visibles y sus animaciones deben activarse según `EquippedWeaponId`; no debe existir un prefab de jugador completo por arma.

### 5.6 Tipos de disparo

#### Hitscan simple

Para pistola, subfusil, fusil y sniper:

- El servidor valida cadencia y munición.
- El servidor realiza el raycast y aplica daño.
- El cliente predice feedback visual y sonoro.
- El resultado de daño siempre es autoritativo.

El rifle actual aporta una base reutilizable, aunque no implementa compensación de lag mediante rewind. Existe un historial de movimiento, pero hoy no se usa para resolver impactos retrospectivos.

#### Hitscan disperso

Para la escopeta:

- Un disparo genera varios pellets o rayos.
- Cada pellet tiene dirección de dispersión y daño propios.
- El servidor debe generar el patrón de forma determinista.
- Cliente y servidor deben compartir semilla o patrón para que los VFX coincidan.
- Deben definirse cantidad de pellets, cono, alcance y daño por pellet.

La “Shotgun” actual no implementa esto: está configurada como un proyectil único de daño directo.

#### Proyectiles especiales descartados

El catálogo final contiene únicamente pistola, subfusil, escopeta, fusil y sniper. Ninguna utiliza proyectiles simulados en vuelo: las cuatro armas comunes son hitscan simple y la escopeta es hitscan disperso mediante varios rayos. No se implementarán cohetes, lanzagranadas, granadas, daño de área ni daño propio explosivo.

La base heredada de movimiento, reconciliación, daño directo y AoE de proyectiles no forma parte del objetivo. Se conservará solo mientras puedan existir dependencias del template y luego se auditará y retirará por lotes, después de estabilizar las cinco armas definitivas.

### 5.7 Pickups de armas

#### Pickup colocado en el mapa

Cada spawnpoint de arma se coloca manualmente y referencia una definición de arma.

El pickup debe tener:

- Estado disponible/no disponible controlado por servidor.
- Arma asociada.
- Cantidad inicial para primer pickup.
- Cantidad para pickup repetido.
- Tiempo de respawn configurable.
- Modelo de la propia arma.
- Pulso de emisión o parpadeo suave local; no hace falta replicar cada cambio visual.

El contacto es suficiente: no existe botón de interactuar.

El servidor resuelve el pickup de forma atómica para que dos jugadores no puedan consumir el mismo objeto en el mismo tick.

Comportamiento recomendado:

- Si el arma no estaba desbloqueada: desbloquear, conceder munición inicial y autoequipar.
- Si ya estaba desbloqueada: sumar munición y conservar el arma actualmente equipada.
- Si no puede conceder arma ni munición: mantener el pickup disponible.
- Tras consumirse: ocultar/desactivar y comenzar respawn.

#### Arma soltada al morir

Es un pickup dinámico distinto del spawnpoint:

- Se crea en la posición de muerte.
- Guarda `WeaponId` y la munición que quedaba.
- No está unido a un respawn fijo.
- Se consume una sola vez.
- Solo se crea si la munición restante es mayor que 0.
- La pistola sigue exactamente esta regla: se suelta si estaba equipada y conservaba munición.
- Si el receptor no tenía el arma, la desbloquea y la equipa.
- Si ya la tenía, suma la munición transportada.

El tiempo de permanencia debe ser configurable para evitar acumulación. El mapa no necesita un spawnpoint fijo de pistola: obtenerla de otro jugador muerto es una fuente excepcional pero válida de munición.

### 5.8 Salud y daño

- La vida máxima inicial es 100 mientras no se defina otro valor.
- El servidor es autoridad sobre vida, curación, daño y muerte.
- Un pack aplica:

```text
vidaFinal = min(vidaActual + curaciónDelPack, vidaMáxima)
```

- Con 99/100 y un pack de 30, el jugador consume el pack y queda en 100.
- La propuesta base es no consumirlo cuando ya está exactamente en vida máxima.
- El pack se activa por colisión, sin interacción.
- Su disponibilidad y respawn se controlan en servidor.
- El efecto visual de parpadeo puede ejecutarse localmente a partir del estado replicado.

Los valores de curación, tiempo de respawn y modelo deben ser datos configurables por prefab o definición.

## 6. Contrato de autoridad de red

| Estado o acción | Fuente de verdad | Tratamiento recomendado |
|---|---|---|
| Input de movimiento, salto, dash, disparo y slot | Cliente propietario | Se envía como comando; servidor valida |
| Posición y velocidad | Servidor con predicción del propietario | Cliente predice; servidor reconcilia |
| Cargas de doble salto y dash | Estado predicho y validado por servidor | Deben formar parte del mismo estado determinista |
| Configuración y reloj de partida | Servidor | Replicación a todos |
| Puntos, kills, accidentes y resultado | Servidor | Replicación a todos |
| Vida y daño | Servidor | Cliente solo presenta feedback |
| Arsenal y munición | Servidor | El cliente puede anticipar solo presentación |
| Disponibilidad de pickups | Servidor | Replicar estado; animación visual local |
| Pickup dinámico soltado | Servidor | Ghost o entidad replicada con payload |
| Hits hitscan | Servidor | Feedback visual predicho |
| Proyectiles especiales | Fuera de alcance | El prototipo heredado se audita y retira; no agregar autoridad ni ghosts nuevos |
| Skin/color | Servidor valida un ID permitido | Replicación cosmética, sin gameplay |

## 7. Menú, conexión y personalización

### 7.1 Problemas actuales

El menú actual mezcla rutas que ya no pertenecen al alcance del juego:

- `Relay` frente a `Direct`.
- Sesiones de Relay y conexión por IP.
- Terminología inconsistente entre `Create or Join Session`, `Start Host` y `Connect to Server`.
- Nombre de sesión, IP y puerto aunque una partida directa solo necesita dirección y puerto.
- Elección de clase Rifle/Shotgun.

Además, elegir clase cambia prefab, arma y velocidad, por lo que no basta con ocultar el control visual.

### 7.2 Flujo recomendado

La UI principal debería expresar intenciones:

- `Crear partida directa`.
- `Unirse por IP`.
- `Nombre`.
- `Cosmética`, si ya está implementada.

`Crear partida` abre una configuración con:

- Duración: 2, 5 o 10 minutos.
- Puerto.
- Botón `Iniciar como host`.

`Unirse a partida` solicita:

- Dirección IP.
- Puerto.
- Botón `Conectar`.

No hacen falta nombre, privacidad ni código de sesión. La terminología debe dejar claro que el jugador está iniciando una instancia como host o conectándose directamente. Una nota breve como “Conexión directa por IP; usa una red local o virtual compartida” es suficiente para explicar el alcance sin convertir la pantalla en documentación de red.

Relay no forma parte del producto objetivo actual. Primero se eliminará de la navegación visible; su código y paquetes se retirarán más tarde en un bloque de limpieza independiente, después de validar que host y cliente directos funcionan sin dependencias indirectas.

### 7.3 Nombre y cosmética

El nombre puede conservarse, con límite y validación en servidor.

La selección `CharacterIndex` debe desaparecer como decisión de gameplay. Si se agrega personalización, debe reemplazarse por algo como:

- `CosmeticId`, o
- `ColorId`.

Ese valor solo puede alterar material, color o mesh visual permitido. No puede seleccionar arma inicial, prefab de colisión, velocidad ni estadísticas.

## 8. Recomendación sobre UI Toolkit

Se recomienda conservar UI Toolkit.

Migrar ahora a Canvas obligaría a recrear:

- Menú.
- Popups de conexión.
- Pantalla de carga.
- HUD.
- Leaderboard.
- Feed de kills.
- Pausa.
- Respawn.
- Pantalla de resultado.

Esa migración no aporta una ventaja directa a las mecánicas objetivo y aumentaría el área de riesgo.

Para trabajar con la UI actual:

- Editar estructura en `Assets/UI Toolkit/GameUI/*.uxml`.
- Editar estilos generales en `GameUIStyleSheet.uss`.
- Editar HUD en `PlayerHUD.uss`.
- Mantener sincronizados los atributos `name` de UXML con las consultas `Q<T>("name")` de los scripts.
- Usar `GameSettings` o un modelo específico como fuente de binding.
- Modificar `UI.prefab` solo cuando se agrega o elimina un `UIDocument`.

Para añadir duración al popup del host, conceptualmente hacen falta un control UXML, una propiedad de configuración y la propagación al estado autoritativo de partida. No hace falta cambiar de tecnología de UI.

Canvas/uGUI puede evaluarse en el futuro para elementos world-space muy concretos, pero mezclar ambos sistemas sin necesidad también añade complejidad de input y orden de render.

## 9. Hallazgos técnicos y candidatos de optimización

Ningún elemento de esta sección debería borrarse antes de una validación independiente.

### 9.1 Código y datos que contradicen el objetivo

- Toda la rama de sprint.
- Input `Sprint` en `Shift`, que debe convertirse en dash.
- Detector de doble tap para dash.
- Input, estado, timer, animaciones, HUD y SFX de recarga. El gameplay y los campos de `WeaponData` quedaron retirados el 5 de agosto de 2026; los restos serializados heredados se auditarán en F12.4.
- `MagazineSize` usado como cargador. Resuelto el 5 de agosto de 2026 al migrar los cinco assets a munición total explícita.
- Selector de clase y `CharacterIndex`.
- Prefabs completos Rifle y Shotgun como representación de “clase”.
- `PlayerRifleEntityPrefab` y `PlayerShotgunEntityPrefab`.
- Lógica de spawn que decide prefab, arma y munición desde el índice de clase.
- Acciones heredadas de Input System que hoy no participan del objetivo, entre ellas `Interact`, `Crouch`, `Previous`, `Next`, duplicados de movimiento y acciones FPS no usadas.

La limpieza debe hacerse junto con el reemplazo funcional correspondiente, nunca como una eliminación masiva previa.

### 9.2 Inconsistencias confirmadas

- La sesión anuncia un máximo de 32 jugadores.
- `PlayerGhostManager` declara un máximo de 4.
- El driver de servidor reserva colas pensando en 1000 jugadores.
- El respawn dura 5 segundos tanto en servidor como en UI mediante constantes separadas.
- Los dos prefabs de jugador duplican tuning y ya difieren en velocidad de sprint.
- La cadencia heredada se guardaba en `CooldownInMs` pese a estar expresada en segundos. Resuelto el 5 de agosto de 2026 con `FireIntervalSeconds` como única fuente.
- El HUD calcula el color de vida dividiendo por 100 en lugar de usar siempre `MaxHealth`.
- `RespawnScreen.uxml` no tiene referencias serializadas; la UI activa usa `Respawn.uxml`.
- La tabla ordena empates por menos deaths, pero la victoria actual considera ganadores a todos los empatados en kills.
- El historial de movimiento no se utiliza todavía para compensación de lag de hitscan.

### 9.3 Assets candidatos

El contenido bajo `Assets` ocupa aproximadamente:

- Arte: 193,4 MB.
- Audio: 85,6 MB.
- Tutorial: 2,7 MB.

Un escaneo estático de GUIDs encontró:

- 92 WAV sin referencias serializadas, aproximadamente 75,9 MB.
- 114 archivos de arte sin referencias serializadas, aproximadamente 38,1 MB.
- Entre ellos, `Assets/Art/Environment/Mapa Rojo/pvp_map.fbx`, de aproximadamente 10 MB.
- Tres pistas de ambiente/música de la plantilla suman aproximadamente 59 MB y no presentan referencias serializadas.

Esto no equivale automáticamente a contenido incluido en el build. Unity normalmente excluye assets que no son alcanzables desde escenas, Resources o Addressables. Limpiarlos puede mejorar tamaño de repositorio e importación aunque no cambie memoria o build. Antes de borrar se debe comprobar:

- Addressables.
- Cargas por código.
- Subassets de FBX.
- Uso previsto en mapas futuros.
- Dependencias de materiales, animadores y VFX.

La escena original de la plantilla ya fue eliminada, por lo que los modelos y texturas de entorno exclusivos de aquella escena son candidatos especialmente fuertes. Aun así, arte y audio deben auditarse en bloques distintos. El audio requiere escucha y verificación manual: que no tenga una referencia serializada no demuestra que no se cargue por nombre o que no se quiera reutilizar.

`TutorialInfo` y UXML alternativos son candidatos de bajo riesgo, pero también deben retirarse en una tarea separada y reversible.

### 9.4 Paquetes y rutas de conexión

El proyecto conserva soporte para:

- Relay.
- Host y cliente directos.
- Servidor dedicado.
- UGS Multiplay.
- Build Android y móvil.

La ruta de producto decidida es host/cliente directo por IP y puerto. Relay, UGS Multiplay, móvil y cualquier bootstrap exclusivo de esas rutas son candidatos de limpieza, pero deben retirarse de uno en uno después de validar que no participan del arranque de worlds, baking o builds directos.

El objetivo de concurrencia es:

- 2 jugadores como mínimo funcional.
- 4 jugadores como objetivo ideal y obligatorio de validar.
- 8 jugadores como techo arquitectónico y prueba de capacidad.
- Ningún requisito por encima de 8.

Quitar paquetes o bootstrap de red prematuramente puede romper generación de worlds, baking o builds aunque una referencia no sea obvia en C#.

## 10. Riesgos principales para futuras modificaciones

1. **Divergencia de predicción:** cliente y servidor deben ejecutar la misma regla de movimiento y consumo de munición.
2. **Serialización:** cambiar `ControllerState` o componentes ghost puede invalidar snapshots o prefabs.
3. **Prefabs duplicados:** corregir solo Rifle o solo Shotgun produce jugadores con reglas diferentes.
4. **Autoridad de pickups:** resolverlos solo por trigger de cliente permitiría dobles consumos o trampas.
5. **Acoplamiento visual:** arma, brazos, animación, retícula, audio y projectile prefab están distribuidos entre varios sistemas.
6. **Fin de partida:** todos los sistemas mutables deben respetar la fase `Finished`.
7. **Escenas híbridas:** el servidor usa entidades y también física/colliders de GameObjects por capas.
8. **Regresión manual:** por decisión de alcance no se agregarán tests automatizados. Cada bloque necesita una matriz manual breve, repetible y multicliente, con evidencia de resultado.

## 11. Decisiones de diseño consolidadas

| Decisión | Regla acordada |
|---|---|
| Empate al finalizar | `Empate` para todos los jugadores igualados en el máximo puntaje; sin overtime |
| Inicio del reloj | Cuando el primer jugador haya sido creado y pueda jugar |
| Entrada a partida ya iniciada | Permitir mientras quede tiempo; recibe estado inicial y score 0 |
| Salida tras el resultado | `Salir al menú` y toggle `Rematch`; resultados pueden permanecer indefinidamente |
| Rematch | Umbral `max(2, ceil(51%))`, cuenta de 10 s cancelable y reinicio en la misma sesión |
| Score | `Puntos = Kills - Accidentes`; una muerte ambiental suma accidente sin borrar kills |
| Delay de respawn | Mantener 5 s inicialmente, pero como configuración única |
| Dash sin dirección | No ejecutar |
| Dash con diagonal | Ocho direcciones normalizadas y buffer corto para componer input |
| Plataforma y cargas aéreas | Recargar doble salto y dash al lanzar |
| Pickup de arma repetido | Sumar munición sin autoequipar |
| Pickup con munición al máximo | No consumir |
| Pack de salud con vida máxima | No consumir |
| Munición máxima por arma | Sí, configurable |
| Respawn de pickups de mapa | Sí, tiempo configurable por tipo/spawnpoint |
| Vida de arma soltada | Despawn configurable para evitar acumulación |
| Soltar pistola al morir | Sí, si está equipada y tiene munición mayor que 0 |
| Arma soltada con 0 balas | No crear pickup |
| Gatillo | Configurable entre semiautomático y automático, siempre con click izquierdo |
| Catálogo final | Pistola, subfusil, escopeta hitscan dispersa, fusil y sniper; sin armas de proyectiles ni explosivos |
| Conexión visible al jugador | Solo host/cliente directo por IP y puerto |
| Cosmética | Separada de gameplay y última prioridad |
| Máximo de jugadores | 2 mínimo, 4 ideal validado, 8 techo |
| Pruebas | Manuales; no agregar infraestructura de tests automatizados |

Las recomendaciones no corregidas por el usuario se toman como baseline para el desglose de tareas.

## 12. Criterios para el futuro desglose

Cuando se convierta este documento en tareas, cada bloque debería:

- Cambiar un único contrato de gameplay.
- Indicar explícitamente qué lado toca: cliente, servidor, ghost, GameObject, UI o datos.
- Mantener el proyecto compilable al terminar.
- Incluir una prueba manual host + cliente.
- Incluir casos con latencia o pérdida simulada cuando afecte predicción.
- Evitar mezclar eliminación de assets con cambios de mecánica.
- Dejar valores de tuning en datos serializados.
- Comprobar muerte/respawn y fin de partida si modifica estado persistente del jugador.
- Tener un criterio de reversión claro.

La planificación debe priorizar coherencia del modelo de jugador y movimiento antes de construir pickups o consolidar el catálogo de armas. El prototipo de proyectiles debe permanecer aislado hasta que arsenal, munición, pickups, daño y ciclo de vida estén estabilizados; entonces se auditará y retirará por lotes.

## 13. Referencias técnicas de movimiento

- [Unity — `CharacterController.Move`](https://docs.unity3d.com/ScriptReference/CharacterController.Move.html): `Move` restringe el desplazamiento por colisiones y no aplica gravedad automáticamente.
- [Unity — componente Character Controller](https://docs.unity3d.com/6000.0/Documentation/Manual/class-CharacterController.html): controlador orientado a personajes FPS/TPS sin física de `Rigidbody`; documenta `Slope Limit`, `Step Offset`, `Skin Width`, `Min Move Distance` y geometría de la cápsula.
- [Unity — `CollisionFlags.Below`](https://docs.unity3d.com/ScriptReference/CollisionFlags.Below.html): permite distinguir contacto inferior informado por la última llamada a `Move`.
