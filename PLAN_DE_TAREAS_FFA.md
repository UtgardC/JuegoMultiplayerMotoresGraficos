# Plan de tareas por bloques — Arena FPS FFA

Fecha: 24 de julio de 2026  
Documento base: `AUDITORIA_Y_DISENO_FFA.md`  
Proyecto auditado: `C:\Users\Usuario\Documents\PRODUCCIONES\NuevoJuegoMultiplayer`  
Estado: planificación y seguimiento de implementación por bloques

## 1. Objetivo del plan

Transformar progresivamente la plantilla Multiplayer FPS en un FFA de arena personalizado sin realizar una reescritura masiva ni mezclar varios contratos de red en un mismo cambio.

El orden prioriza:

1. Estabilizar movimiento, caída y audio.
2. Unificar el jugador y la conexión directa.
3. Consolidar reglas de partida, score y fin de juego.
4. Construir el arsenal por slots.
5. Agregar pickups y ampliar el combate.
6. Completar el catálogo hitscan definitivo y dejar cosmética y limpieza agresiva para el final.

No se agregarán tests automatizados. Cada bloque incluye una validación manual proporcional a su riesgo.

### 1.1 Registro de ejecución

#### MOV-001 — Caída larga detenida con estado `Falling`

**Fecha:** 24 de julio de 2026.

**Bloques relacionados:** F0.1, F1.1 y sub-bloque F1.5a.

**Estado:** corrección validada manualmente.

La telemetría F1.1 permitió reproducir el defecto. Durante una caída larga, el servidor registró simultáneamente:

```text
state=Falling
grounded=False
collisionFlags=Below
requestedMove=(0, negativo, 0)
appliedMove=(0, 0, 0)
```

La velocidad continuaba acumulándose aproximadamente desde `-44` hasta `-166` mientras el desplazamiento permanecía bloqueado. El cliente alternaba repetidamente entre `Falling` y `Standing`.

La investigación encontró dos desacuerdos:

1. `CharacterController.Move` ya había informado una colisión inferior, pero el spherecast de `UpdateGround` podía fallar después de un desplazamiento vertical grande.
2. Los GameObjects de simulación `ServerPlayer` y `ClientPlayer` coexistían en la misma escena física, sus capas podían colisionar y ningún consumidor utilizaba el método existente `SetExcludeLayers`.

La corrección F1.5a:

- Excluye `ClientPlayer` del `CharacterController` de servidor y `ServerPlayer` del controlador de cliente.
- Captura el contacto producido durante `CharacterController.Move`.
- Solo acepta `CollisionFlags.Below` como suelo cuando el contacto pertenece a `GroundLayers`, supera el filtro de rol cliente/servidor y posee una normal ascendente.
- Conserva el spherecast como segunda fuente de grounded.
- Registra `groundSource=probe`, `move` o `probe+move` para la verificación.

La repetición manual confirmó que el jugador vuelve a acelerar durante toda la caída y aterriza sin quedar físicamente detenido mientras el estado continúa en `Falling`. El log posterior tampoco muestra el patrón anterior del servidor con `collisionFlags=Below`, `grounded=False` y `appliedMove=0` durante varios segundos.

F1.5 no se considera completado todavía: con MOV-001 validado, quedan pendientes la geometría del probe, normal mínima caminable y el cierre de F1.6/F1.7.

#### PLAYER-001 — Igualación temporal de movilidad entre clases

**Fecha:** 24 de julio de 2026.

**Bloque relacionado:** F2.1.

**Estado:** cerrado sin validación A/B; reemplazado por el corte directo PLAYER-002.

La comparación de los prefabs Rifle y Shotgun confirmó que ya compartían configuración de `CharacterController`, gravedad, velocidad terminal, salto, doble salto, dash y detección de suelo. La única diferencia de movilidad era `SprintSpeed`: Rifle usaba `10` y Shotgun `12`.

Se adoptó temporalmente el valor `10` de Rifle como base canónica y se aplicó también a Shotgun. No se modificaron modelos, armas, animaciones, identificadores de ghost ni puntos de disparo. Tampoco se retiró todavía la selección de clase: conservarla durante esta prueba permite comprobar que ambas opciones producen la misma movilidad antes de cortar una de las rutas.

La desactivación del sprint pertenece a F3.2; adelantarla aquí mezclaría dos contratos observables.

#### PLAYER-002 — Jugador único y retiro de la clase Shotgun

**Fecha:** 24 de julio de 2026.

**Bloques relacionados:** F2.2, F2.3, F2.4 y F2.5.

**Estado:** validado manualmente en Unity y conexión directa 2P.

Por decisión de alcance, se omitió la prueba A/B de PLAYER-001 y se realizó el corte completo a un jugador de gameplay:

- `ArmaturePlayer_Rifle` queda como prefab canónico temporal para todos los jugadores.
- El servidor ya no recibe ni consulta un índice de clase; join y respawn siempre instancian el mismo prefab.
- `CharacterIndex` fue retirado del RPC y del estado persistente de la conexión.
- `PlayerCharacter` y su `PlayerPrefs` fueron retirados de `GameSettings`.
- El selector Rifle/Shotgun fue retirado del UXML y de su binding en `MainMenu`.
- El authoring, la SubScene, la colección de ghosts y Addressables conservan una sola referencia de jugador.
- Se eliminó `ArmaturePlayer_Shotgun.prefab` como clase jugable.

Los datos, audio, VFX, modelos y animaciones de la escopeta se conservan porque pueden reutilizarse cuando el arma sea incorporada al arsenal por slots. El prefab canónico continúa temporalmente con el arma e ID que ya utilizaba Rifle; cambiar el arma inicial por la pistola corresponde a F7.

Mapa mínimo del prefab canónico:

- La raíz `ArmaturePlayer_Rifle` contiene ghost, `CharacterController`, movimiento, estado de jugador y referencias de presentación.
- `ViewPoint` es el objetivo de cámara y contiene `ShotOrigin`, usado por la lógica actual de disparo.
- `Armature_1P` es la presentación del dueño local y conserva el fusil temporal y `VisualShotOrigin1P`.
- `Armature_3P` es la presentación visible para otros jugadores y conserva `VisualShotOrigin3P`.
- `OwnerVisuals` y `OtherPlayerVisuals` seleccionan cuál de las dos presentaciones se activa según el dueño del ghost.

La validación confirmó que el selector dejó de aparecer y que host y cliente pudieron conectarse y generar el mismo jugador. Durante la prueba se detectó el defecto visual MOV-002, independiente de la selección de clase.

#### MOV-002 — Animación aérea persistente tras doble salto desde caída larga

**Fecha:** 24 de julio de 2026.

**Estado:** validado manualmente el 27 de julio de 2026.

**Secuencia:** caída larga → activar doble salto cuando el Animator ya está en `JumpLoop` → aterrizar.

La telemetría confirmó que la simulación pasaba correctamente de `Falling` a `Jumping`, regresaba a `Falling` y finalmente aterrizaba en `Standing`. El problema era exclusivamente visual:

1. El doble salto emitía un nuevo trigger `Jump`.
2. Los Animator Controllers 1P y 3P no tenían una transición `JumpLoop → JumpStart`.
3. Por ello, el trigger permanecía sin consumir.
4. `Land` llevaba correctamente a `JumpLand`, pero al regresar a locomoción el trigger `Jump` pendiente volvía a iniciar `JumpStart → JumpLoop`, ya sin un futuro evento de aterrizaje que permitiera salir.

La corrección agrega `JumpLoop → JumpStart` condicionada por `Jump` en ambos Animator Controllers. Así el doble salto reinicia y consume inmediatamente su animación. Como defensa adicional, el manejo de `Land` limpia cualquier trigger `Jump` todavía pendiente antes de emitir el aterrizaje.

El dash no presentaba el defecto porque cambia el estado físico a `Jumping` sin generar `JumpTriggered`.

La validación posterior confirmó que, tras una caída larga, activar el doble salto y aterrizar ya devuelve correctamente la presentación del jugador a locomoción.

#### NET-UI-001 — Aviso de ingreso duplicado en el host

**Fecha:** 27 de julio de 2026.

**Estado:** corrección implementada; pendiente de validación manual Direct 2P.

El servidor enviaba `PlayerJoinedEntryRpc` a todos los clientes y además llamaba directamente al `ActionFeed`. Como el host también posee un mundo cliente, su interfaz recibía ambas rutas y mostraba dos veces `<jugador> has joined`.

La corrección conserva una única autoridad de presentación: el servidor solo difunde el RPC y cada mundo cliente lo consume una vez. Se retiró también la llamada local equivalente del kill feed, que tenía el mismo riesgo de duplicación en el host.

#### DASH-001 — Migración completa de sprint/doble tap a dash con `Shift`

**Fecha:** 27 de julio de 2026.

**Estado:** comportamiento base validado manualmente el 27 de julio de 2026; prueba de latencia `V4` diferida.

Los seis pasos se implementaron como un único corte vertical porque el nombre de la acción, el comando de red, la predicción y el controlador forman un contrato que debe compilar en conjunto:

- `Shift` genera una solicitud por flanco; mantenerlo pulsado no repite el dash.
- Una ventana de composición de `0,10 s` acepta dirección→`Shift`, `Shift`→dirección y la segunda tecla necesaria para una diagonal.
- Si ambas componentes ya están presentes, el dash diagonal se ejecuta inmediatamente; una cardinal espera el final de la ventana breve.
- Las ocho direcciones se cuantizan y normalizan, por lo que una diagonal no obtiene distancia adicional.
- El impulso fija su dirección al comenzar, cancela la velocidad vertical previa y aplica un impulso vertical leve.
- Solo existe una carga aérea; tocar suelo o usar una plataforma de impulso la restaura.
- Se retiraron sprint, doble tap y sus estados/configuración. Disparar y recargar ya no dependen de una condición de sprint inexistente.

#### JUMPPAD-001 — Dirección 3D configurable y lanzamiento completo

**Fecha:** 27 de julio de 2026.

**Estado:** dirección configurable validada; la primera prueba de lanzamiento angular detectó pérdida prematura de momento horizontal, corregida en JUMPPAD-002. La recarga de habilidades sigue pendiente de comprobación dirigida.

La auditoría confirmó que las plataformas son `MonoBehaviour` de escena consultados por la misma ruta de controlador en predicción y servidor; no existe un baker ECS que deba duplicar la configuración.

- El prefab incorpora un hijo `LaunchDirection`. Su eje Y verde define la dirección y puede rotarse sin inclinar el collider de la plataforma.
- Al seleccionar la plataforma se dibuja una flecha cian que permite revisar visualmente el vector.
- `Launch Speed` sigue siendo una magnitud independiente y el vector final es dirección normalizada × velocidad.
- Al activar la plataforma se reemplazan tanto la velocidad horizontal como la vertical del jugador.
- Se conserva la protección de una activación por entrada al trigger.
- El mismo evento restaura doble salto y dash, y cancela cualquier dash que todavía estuviera activo.
- La configuración por defecto continúa siendo vertical y conserva la velocidad `30` del prefab existente.

#### JUMPPAD-002 — Persistencia del momento horizontal

**Fecha:** 27 de julio de 2026.

**Estado:** validado manualmente el 27 de julio de 2026.

La dirección y la magnitud del vector se calculaban correctamente, pero sus componentes seguían dos rutas distintas:

- La componente vertical se almacenaba en `JumpFallSpeed` y permanecía durante toda la trayectoria.
- La componente horizontal se almacenaba en `MovementRequest`; en el siguiente tick, la aceleración normal la interpolaba inmediatamente hacia la velocidad de caminar.

La corrección marca el momento horizontal del jump pad dentro del `StateFlags` ya existente y conserva esa velocidad mientras el jugador está en el aire. El estado termina al tocar suelo o al ejecutar un dash, que reemplaza explícitamente la trayectoria. Las plataformas exclusivamente verticales no bloquean el control horizontal normal.

La validación confirmó que la trayectoria angular mantiene su momento hasta aterrizar y que un dash puede reemplazarla de forma intencional.

#### MATCH-CONFIG-001 — Contrato replicado de configuración de partida

**Fecha:** 27 de julio de 2026.

**Bloque relacionado:** F4.1.

**Estado:** validado manualmente el 27 de julio de 2026 en conexión Direct 2P.

El ghost autoritativo del leaderboard incorpora `ServerMatchConfig`, con tres valores escritos y validados por el servidor:

- `DurationSeconds`, con default de 300 s y mínimo de 1 s.
- `RespawnDelaySeconds`, con default de 5 s y mínimo de 0 s.
- `MaxPlayers`, con default y techo de 8, y mínimo de 2.

Los tres campos se replican a los clientes. Servidor y cliente registran una única línea `[MatchConfig]` al publicar o recibir el contrato, lo que permite comprobar este bloque sin anticipar los siguientes. La prueba Direct confirmó en consola la publicación del servidor y la recepción del cliente con los valores `300 / 5 / 8`.

El máximo de 8 se incorporó posteriormente a sesiones, reservas de red y aceptación de jugadores mediante F4.7.

#### MATCH-CLOCK-001 — Reloj alimentado por `ServerMatchConfig`

**Fecha:** 27 de julio de 2026.

**Bloque relacionado:** F4.2.

**Estado:** validado manualmente el 27 de julio de 2026 con una duración abreviada.

Al inicializarse, el servidor publica el contrato validado y usa inmediatamente su `DurationSeconds` para el estado de espera. Cuando entra el primer jugador, el inicio de partida vuelve a leer ese componente autoritativo y reinicia el reloj con la duración configurada.

El cliente utiliza la duración replicada como presentación provisional hasta recibir el primer `MatchState`; desde entonces conserva la interpolación y sincronización existentes. El campo serializado del prefab queda limitado a producir el valor inicial del contrato y ya no es consultado directamente por el reloj.

La validación confirmó que modificar `Match Duration Seconds` cambia el inicio del reloj y que la partida finaliza correctamente al alcanzar cero.

#### RESPAWN-CONFIG-001 — Respawn alimentado por `ServerMatchConfig`

**Fecha:** 27 de julio de 2026.

**Bloque relacionado:** F4.3.

**Estado:** validado manualmente el 28 de julio de 2026 con valores distintos del default.

Al detectar una muerte, el servidor crea `PendingRespawn` con el `RespawnDelaySeconds` del contrato autoritativo en lugar de usar `5f`. El log de muerte incluye ahora la duración elegida para facilitar la comprobación.

La pantalla de respawn elimina su constante independiente y obtiene el mismo valor desde el leaderboard del mundo cliente. Si el contrato aún no estuviera disponible, ambos lados conservan `5 s` únicamente como fallback defensivo.

La validación confirmó que modificar `Respawn Delay Seconds` cambia de forma consistente la cuenta de la UI y el momento efectivo de reaparición.

#### DIRECT-HOST-UI-001 — Duración seleccionable al iniciar como host Direct

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F4.4.

**Estado:** validado manualmente el 28 de julio de 2026.

El popup de host conserva el puerto y presenta un `RadioButtonGroup` con `2`, `5` y `10` minutos. Tanto el botón del menú como el título y la confirmación del popup usan explícitamente la terminología `Direct Host`, acompañada por una explicación breve sobre red local o virtual.

La selección se persiste como preferencia de interfaz, pero solo se confirma como override de partida después de aceptar correctamente el popup. Cancelar o iniciar otro tipo de conexión limpia el override. Al crear el mundo servidor, el leaderboard consume ese valor y lo valida antes de publicar `ServerMatchConfig`; el campo del prefab continúa siendo el fallback para arranques sin menú.

La consola registra `[DirectHost][MatchConfig]` al confirmar y los mensajes `[MatchConfig]` existentes permiten comprobar que el valor elegido llegó como `120`, `300` o `600` segundos.

La validación confirmó que las opciones modifican correctamente la duración real, y que `Cancel` vuelve al menú sin iniciar la carga.

#### DIRECT-MENU-001 — Navegación principal exclusivamente Direct

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F4.6, adelantado por decisión de alcance.

**Estado:** validado manualmente el 28 de julio de 2026.

El menú principal elimina el selector `Relay / Direct`, el nombre de sesión y `Create or Join Session`. Tras el nombre del jugador solo quedan las dos entradas válidas:

- `Start Direct Host`.
- `Connect to Server`.

También se retiró `ConnectionMode` de `GameSettings`, ya que no conserva consumidores. `SessionName`, `CreationType.CreateOrJoin` y los servicios Relay permanecen temporalmente en backend porque su retirada técnica corresponde a F12.3; ya no existe navegación visible que pueda activarlos.

La limpieza del controlador del menú elimina bindings y callbacks obsoletos, y agrega la desuscripción que faltaba para `Start Direct Host`. La validación confirmó que solo aparecen las dos rutas Direct y que ambas conservan sus popups.

#### PLAYER-LIMIT-001 — Techo coherente de ocho jugadores

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F4.7.

**Estado:** validado manualmente el 28 de julio de 2026.

`GameManager.MaxPlayers = 8` queda como techo compartido por sesiones, servidor dedicado, configuración replicada y reservas de red. Los valores históricos se resolvieron según su función:

- Las sesiones dejaron de anunciar `32` plazas y pasan a usar `8`.
- Las colas del driver servidor dejaron de reservar para `1000` jugadores; ahora estiman tráfico para ocho.
- La lista de comandos de movimiento conserva crecimiento dinámico, pero su capacidad inicial se expresa como ocho jugadores por cuatro comandos estimados.
- Se eliminó el `k_MaxTotalPlayers = 4` sin consumidores de `PlayerGhostManager`.

Al recibir una solicitud de ingreso, el servidor cuenta conexiones ya incorporadas y usa `ServerMatchConfig.MaxPlayers` cuando está disponible. Al alcanzar el límite, rechaza la solicitud antes de generar jugador, input o fila de score. No se exige una prueba local con ocho instancias en este bloque; la validación de carga queda diferida, pero no permanece ningún límite arquitectónico en cuatro.

La regresión Direct con host y cliente confirmó que el contrato se recibe con `maxPlayers=8`. La validación de carga con 5–8 instancias continúa diferida porque no es necesaria para cerrar la normalización arquitectónica.

#### SCORE-CONTRACT-001 — Contrato explícito de kills, accidentes y puntos

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F5.1.

**Estado:** validado manualmente el 28 de julio de 2026.

Cada `PlayerScoreEntry` replica ahora `Kills` y `Accidents`, y expone `Points` como el valor calculado `Kills - Accidents`. Servidor y cliente registran una sola línea `[ScoreContract]` con los tres valores para comprobar que reciben la misma fila.

El campo histórico `Deaths` permaneció de forma temporal para no mezclar este cambio de contrato con la atribución de muertes (F5.2–F5.3). F5.4 lo retiró una vez migrado su último consumidor.

La prueba Direct con host y cliente mostró las líneas `[ScoreContract]` en ambos procesos con `kills=0`, `accidents=0` y `points=0`, confirmando la recepción consistente del nuevo contrato.

#### SCORE-KILL-001 — Acreditación de eliminaciones PvP

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F5.2.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

Las tres rutas de daño letal existentes —hitscan y las dos variantes del proyectil actual— convergen en `LeaderboardManager.AddKill`. El servidor exige que el atacante posea una fila de score antes de acreditar la eliminación; una acreditación válida incrementa `Kills` sin escribir en `Accidents`, por lo que `Points` aumenta en uno.

Cada eliminación válida registra una línea `[Server][Score]` con nombre, kills, accidentes y puntos resultantes. F5.4 retiró posteriormente el dato transitorio `Deaths`; una muerte PvP no altera ningún contador de la víctima.

#### SCORE-ACCIDENT-001 — Accidentes ambientales sin pérdida de kills

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F5.3.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

La única causa ambiental activa actualmente es entrar en un `DeathZone`. Esa ruta llama ahora a `RegisterAccident`: conserva las kills acumuladas, incrementa `Accidents` en uno y deja que `Points = Kills - Accidents` aplique la penalización. El mismo método queda disponible para una futura ruta explícita de suicidio o daño propio.

Cada accidente válido registra una línea `[Server][Score]` con los valores resultantes. El mensaje propio de `DeathZone` ya no describe la implementación anterior como una resta directa: identifica el evento como accidente.

#### SCOREBOARD-001 — Tabla de puntos, kills y accidentes

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F5.4.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

La tabla accesible al mantener `Tab` muestra `Name`, `Points`, `Kills` y `Accidents`. Las filas se ordenan primero por puntos descendentes; para ofrecer una presentación estable, los empates visuales usan kills descendentes, accidentes ascendentes y finalmente `NetworkId`. Estos desempates solo ordenan filas y no rompen el empate lógico de la partida.

La tabla se actualiza inmediatamente al abrirse y luego cada medio segundo mientras permanece visible. Al migrar su último consumidor se eliminó por completo `Deaths` del contrato Ghost, de sus mutaciones y del wrapper de servidor sin llamadas.

#### MATCH-RESULT-001 — Victoria, derrota y empate por puntos

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F5.5.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

El resultado final usa exclusivamente `Points`. Un único jugador con el valor máximo recibe `VICTORIA`; dos o más líderes con el mismo máximo reciben `EMPATE`; cualquier jugador por debajo del máximo recibe `DERROTA`. Los criterios secundarios del orden visual del scoreboard no participan en esta decisión y no existe overtime.

El HUD superior también pasó de mostrar kills a mostrar los puntos locales y el máximo actual, evitando que durante la partida señale como líder a un jugador distinto del que ganaría. Los logs de cierre informan `Winner` para un líder único o `Draw` con todos los líderes empatados.

La presentación personal utiliza verde para victoria, amarillo para empate y rojo para derrota. La composición del scoreboard permanente y los controles de salida/rematch continúan separados en F5.6 y F5.7.

#### FINAL-SCOREBOARD-001 — Resultado y tabla final compuestos

**Fecha:** 28 de julio de 2026.

**Bloque relacionado:** F5.6.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

Durante `MatchPhase.Finished`, el scoreboard se vuelve visible de forma obligatoria y soltar `Tab` ya no puede ocultarlo. El resultado personal ocupa la zona superior y la tabla se ubica debajo, hacia la zona inferior de la pantalla.

Se reutilizan los dos `UIDocument` existentes. El resultado mantiene orden 2000 y la tabla cambia temporalmente de su orden normal 1000 a 2001, por encima del fondo oscuro. Al abandonar la partida se restauran clase visual, visibilidad y orden originales, dejando preparada la futura transición de rematch.

#### EXIT-MENU-001 — Salida explícita desde el resultado

**Fecha:** 29 de julio de 2026.

**Bloque relacionado:** F5.7.

**Estado:** validado manualmente como host individual; salida iniciada por cliente no probada todavía.

La tabla final incorpora `SALIR AL MENÚ`, oculto durante el scoreboard normal de `Tab`. Al finalizar la partida el cursor se libera y el botón utiliza `GameManager.ReturnToMainMenuAsync`, la misma ruta ya validada por el menú de pausa: solicita desconexión, abandona la sesión si existe, destruye los mundos locales, descarga gameplay y restaura el menú.

La acción se bloquea después del primer clic para impedir retornos concurrentes. Si sale un cliente, el host y los demás jugadores permanecen en la pantalla final; si sale el host, los clientes detectan el cierre y ejecutan su retorno normal al menú.

Durante la primera comprobación visual se detectó que `UIDocument.rootVisualElement` era el contenedor automático situado por encima de la jerarquía UXML. La clase `match-finished` quedaba aplicada allí y no coincidía con el selector `.leaderboard-root.match-finished`, por lo que el botón conservaba `display: none`. Se corrigió la referencia para aplicar presentación y visibilidad sobre el elemento UXML `root`. Este defecto era independiente de la cantidad de jugadores.

La visibilidad del botón y el retorno completo al menú como host quedaron validados manualmente el 29 de julio de 2026 en una partida Direct con un único jugador. La ruta iniciada por un cliente comparte la desconexión ya utilizada por el menú de pausa; no se realizó la regresión 2P y se aceptó avanzar conservándola como prueba pendiente.

#### REMATCH-VOTE-001 — Contrato autoritativo de voto por conexión

**Fecha:** 29 de julio de 2026.

**Bloque relacionado:** F6.1.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

El leaderboard incorpora un buffer replicado `RematchVoteEntry`, separado de las estadísticas finales. Cada entrada vincula un `NetworkId` elegible con un booleano serializado como byte. Al desconectarse un jugador se elimina su elegibilidad incluso durante `Finished`, sin modificar su fila congelada de puntos, kills y accidentes.

El cliente solicita un valor explícito mediante `ClientSetRematchVoteRpc`; no envía su identidad. El servidor obtiene el jugador real desde `ReceiveRpcCommandRequest.SourceConnection`, exige una conexión unida y solo acepta el cambio cuando la partida está en `Finished`. Repetir el mismo valor es idempotente.

La API cliente permite solicitar voto o cancelación y leer `votos activos / jugadores elegibles`, incluida la confirmación autoritativa del voto local. F6.4 ya aporta el primer consumidor visible mediante el botón-toggle de la pantalla final.

#### REMATCH-FLOW-001 — Umbral, cuenta regresiva y UI de votación

**Fecha:** 29 de julio de 2026.

**Bloques relacionados:** F6.2, F6.3 y F6.4.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

El servidor publica un `RematchState` replicado con jugadores elegibles, votos activos, votos requeridos, fase y segundos enteros restantes. El requisito se recalcula como `max(2, ceil(0.51 × elegibles))`, por lo que produce 2→2, 3→2, 4→3 y 8→5. Una sola conexión puede votar, pero nunca iniciar la cuenta.

Al alcanzar el umbral comienza una cuenta regresiva autoritativa de 10 segundos. Si un voto se cancela o una desconexión deja el total por debajo del requisito, la cuenta vuelve a estado inactivo. Al llegar a cero se publica `RematchPhase.Ready`; F6.5 será responsable de consumir esa señal y reiniciar el núcleo de partida.

La pantalla final incorpora `REMATCH` como botón-toggle junto a `SALIR AL MENÚ`. Muestra votos actuales/requeridos, elegibles y cuenta regresiva. El texto y el color reflejan el valor confirmado en el buffer replicado, y el control queda bloqueado solo mientras espera confirmación o cuando la señal ya está `Ready`. No se alteraron el tamaño `1248×682` ni las fuentes de 25 px elegidas manualmente para la tabla.

La regresión Direct 2P confirmó voto y cancelación desde ambos jugadores, inicio exclusivo al alcanzar 2/2, cuenta sincronizada, bloqueo del toggle en `Ready` y funcionamiento del botón de salida.

#### REMATCH-CORE-001 — Reinicio del núcleo entre rondas

**Fecha:** 29 de julio de 2026.

**Bloque relacionado:** F6.5.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

Al consumir `RematchPhase.Ready`, el servidor publica `MatchPhase.Restarting`, restaura el reloj a la duración configurada, pone kills y accidentes en cero y desactiva todos los votos sin reemplazar las filas de jugador. En la actualización autoritativa siguiente publica `Running`, evitando que el reloj pierda tiempo durante el reset.

El cliente vuelve a habilitar la presentación de partida, oculta resultado y scoreboard, restaura el orden de los `UIDocument`, recupera los mapas de input que estaban activos y captura nuevamente el cursor. También rearma el registro de final de partida para que una segunda ronda pueda terminar y mostrar un resultado nuevo.

Este bloque conserva deliberadamente posición, vida, munición y entidad actual de cada jugador. F6.6 reemplazará esa continuidad temporal por una reaparición limpia en spawnpoints.

La validación Direct 2P confirmó que, al completar la votación, el reloj y las estadísticas se reinician, la presentación final desaparece y ambos jugadores recuperan el control. También confirmó la continuidad temporal prevista de posición, vida y munición antes de implementar F6.6.

#### REMATCH-LIFECYCLE-001 — Reaparición limpia entre rondas

**Fecha:** 29 de julio de 2026.

**Bloque relacionado:** F6.6.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

El servidor mantiene `Restarting` hasta recibir confirmación de que el reinicio de jugadores fue programado y aplicado. Esto impide que el reloj vuelva a correr mientras todavía existen personajes de la ronda anterior.

Para cada conexión activa se destruyen el personaje y la entidad de input anteriores, se elimina cualquier `PendingRespawn` heredado y se crea un personaje nuevo mediante la misma ruta autoritativa del respawn normal. El nuevo estado comienza con vida máxima, arma inicial, cargador inicial, cargas aéreas sin consumir y estado de movimiento limpio. `JoinedClient.PlayerEntity` también se actualiza en cada respawn.

Los jugadores se distribuyen entre los spawnpoints disponibles con un desplazamiento aleatorio y sin repetir punto mientras haya suficientes. La pantalla de respawn permanece oculta durante `Restarting`, ya que este reemplazo no representa una muerte con espera.

La validación Direct 2P confirmó que el rematch reemplaza correctamente a ambos jugadores, los devuelve a spawnpoints con vida, munición y cargas restauradas, y permite jugar y finalizar la ronda siguiente.

#### PAUSE-RESULT-001 — Pausa coherente con cámara y resultado

**Fecha:** 29 de julio de 2026.

**Bloque relacionado:** corrección de regresiones posterior a F6.6.

**Estado:** validado manualmente el 29 de julio de 2026.

Mientras la pausa está abierta, el lector de input continúa enviando comandos neutrales para mantener viva la conexión, pero conserva el último yaw/pitch acumulado. De esta forma se detienen movimiento, disparo y cámara sin hacer que la vista salte a una rotación cero.

El menú de pausa rechaza `Esc` durante `Finished` y `Restarting`. Si el tiempo termina mientras ya estaba abierto, se cierra automáticamente y mantiene el cursor visible para los controles de resultado. Se eliminó `Quit` de esta pantalla; `Resume` y `Main Menu` permanecen disponibles durante una ronda, y el cierre completo de la aplicación continúa en el menú principal.

La validación confirmó cámara e inputs locales inmóviles durante la pausa, recuperación normal al cerrarla, ausencia del botón `Quit` y bloqueo del menú de pausa detrás del resultado.

#### ROUND-RESET-CONTRACT-001 — Secuencia autoritativa de ronda

**Fecha:** 29 de julio de 2026.

**Bloque relacionado:** F6.7.

**Estado:** implementado; pendiente de validación de baking y replicación.

`MatchState` incorpora `RoundSequence`, un identificador autoritativo persistente: vale `0` mientras se espera el inicio, pasa a `1` al comenzar la primera ronda y aumenta exactamente una vez al entrar en cada reinicio. El mismo valor se mantiene durante `Restarting`, `Running` y `Finished` de esa ronda.

Los sistemas ECS futuros podrán consultar directamente `LeaderboardManager.MatchState`; los consumidores basados en GameObject disponen de `TryGetMatchState`. Un consumidor detectará un reset comparando la secuencia actual con la última procesada y utilizará `MatchPhase.Restarting` cuando necesite ejecutar su limpieza antes de `Running`. No deberá depender del botón, los votos ni `RematchPhase`.

El valor persistente evita perder la señal por orden de actualización o por incorporarse después del frame exacto de transición. Los logs `[Server][RoundContract]` y `[Client][RoundContract]` permiten comprobar el contrato sin crear pickups, drops o proyectiles ficticios. Cada sistema futuro tendrá una tarea separada para integrar su limpieza real.

#### WEAPON-DEFINITION-001 — Contrato estable de arma

**Fecha:** 29 de julio de 2026.

**Bloque relacionado:** F7.1.

**Estado:** carga del registry validada manualmente el 30 de julio de 2026; regresión `V1` completa pendiente.

`WeaponData` incorpora `WeaponId` independiente del orden del registry, slot 1–10, modo de gatillo, intervalo de disparo expresado inequívocamente en segundos, munición inicial, munición por recogida repetida, máximo total y referencias opcionales para visuales de primera persona, tercera persona y pickup. `WeaponType` reserva `HitscanSpread` sin implementar todavía su simulación; pellets y patrón pertenecen a F10.4.

El 5 de agosto de 2026 se completó la migración del contrato moderno: los consumidores de cadencia usan `FireIntervalSeconds` y la munición usa directamente `InitialAmmo`, `RepeatedPickupAmmo` y `MaxAmmo`. Se retiraron de `WeaponData` y de los cinco assets finales los campos heredados `CooldownInMs`, `MagazineSize`, `ReloadTime` y `WeaponReloadSfx`, junto con sus propiedades de fallback `Resolved...`.

`WeaponRegistry` busca por ID estable cuando detecta el esquema nuevo y conserva lookup por índice exclusivamente para registries antiguos cuyos IDs aún estén sin configurar. También expone búsqueda por slot y validación de nombres, rangos, munición, IDs y slots duplicados. `WeaponManager` registra una única línea al cargar un catálogo válido o un error concreto si el contrato está roto.

Los assets heredados se migraron inicialmente sin cambiar sus valores efectivos. La numeración canónica definitiva quedó como pistola `0/slot 1`, subfusil `1/slot 2`, escopeta `2/slot 3`, rifle `3/slot 4` y sniper `4/slot 5`. La escopeta es una definición de arma, no la clase/prefab de jugador Shotgun ya eliminada; su simulación dispersa definitiva se abordará en F10.4.

La ejecución en Unity confirmó el mensaje `[WeaponRegistry] Loaded 2 weapon definitions using stable IDs.`. Esto valida la importación de los campos nuevos y la selección del modo de lookup estable. La comprobación jugable completa del rifle bajo `V1` continúa como regresión heredada.

#### PISTOL-DEFINITION-001 — Pistola registrada en slot 1

**Fecha:** 30 de julio de 2026.

**Bloque relacionado:** F7.2.

**Estado:** carga del registry validada manualmente el 30 de julio de 2026.

Se creó `Pistol.asset` con `WeaponId 0`, slot 1, tipo hitscan y gatillo semiautomático. Sus valores iniciales de tuning son intervalo de 0,3 s, daño 25, alcance 100, munición inicial 40, recarga por pickup repetido 20 y máximo 100. Son valores provisionales y podrán ajustarse cuando F10.1 permita probar la pistola de extremo a extremo.

La definición reutiliza el VFX de impacto y fogonazo compatibles del rifle y los `SoundDef` de disparo/recarga de pistola ya presentes. Las tres referencias de modelo permanecen vacías porque el proyecto no contiene un prefab visual específico identificado como pistola; F7.7 resolverá la presentación equipada sin duplicar el prefab de jugador. El campo de sonido de recarga es compatibilidad temporal y dejará de tener consumidor en F7.9.

La ejecución en Unity confirmó `[WeaponRegistry] Loaded 3 weapon definitions using stable IDs.`. Todavía no existe input para equipar slot 1 y el spawn solicita explícitamente `WeaponIds.AssaultRifle`, por lo que esta tarea no convierte aún la pistola en el arma inicial.

#### WEAPON-ID-MAP-001 — IDs alineados con slots fijos

**Fecha:** 30 de julio de 2026.

**Bloque relacionado:** ajuste preparatorio entre F7.2 y F7.3.

**Estado:** implementado; pendiente de regresión `V1`.

Mientras el catálogo conserve una sola arma fija por slot, se adopta `WeaponId = Slot - 1`: pistola `0/slot 1`, subfusil `1/slot 2`, escopeta `2/slot 3`, rifle `3/slot 4` y sniper `4/slot 5`. `WeaponIds` centraliza estos valores para que gameplay y datos no repitan números mágicos.

El spawn se movió temporalmente de ID 0 a `WeaponIds.AssaultRifle` para conservar el rifle como arma inicial durante F7.3–F7.7. F7.8 cambió esa única referencia a `WeaponIds.Pistol`.

#### OWNED-WEAPONS-001 — Arsenal mínimo replicado por jugador

**Fecha:** 30 de julio de 2026.

**Bloque relacionado:** F7.3.

**Estado:** validado manualmente en Direct host/cliente el 30 de julio de 2026.

El ghost de jugador incorpora el buffer replicado `OwnedWeaponState`, cuyas entradas contienen `WeaponId`, `Slot` y `Ammo`, junto al componente replicado `EquippedWeaponState`. El baker genérico de `PlayerGhost` agrega ambos contratos al prefab sin requerir un segundo prefab de jugador.

Cada spawn, respawn y reaparición por rematch inicializa una única entrada correspondiente al rifle temporal (`WeaponId 4`, slot 5, 30 balas) y lo marca como equipado. Al cerrar F7.3, el disparo y HUD todavía leían los campos heredados de `PredictedPlayerGhost`, por lo que ese bloque no cambió la conducta jugable.

`ServerOwnedWeaponCompatibilitySystem` nació como un puente de migración explícitamente temporal: después del sistema de movimiento copiaba al buffer la munición y el ID equipado heredados. F7.4 invirtió posteriormente este puente al trasladar el consumo autoritativo al arsenal.

La primera compilación dentro de Unity detectó `CS1654` al intentar modificar el `DynamicBuffer` desestructurado directamente por el `foreach`. Se corrigió consultando las entidades y obteniendo dentro del bucle su buffer mutable mediante `SystemAPI.GetBuffer`; no cambia el contrato ni el comportamiento previsto de F7.3.

Los logs `[Server][OwnedWeapons]` y `[Client][OwnedWeapons]` permiten verificar una entrada, rifle equipado, slot y munición tanto al aparecer como después de un respawn, sin agregar armas ficticias ni controles de selección anticipados.

#### OWNED-AMMO-001 — Consumo autoritativo desde el arsenal

**Fecha:** 30 de julio de 2026.

**Bloque relacionado:** F7.4.

**Estado:** validación funcional Direct host/cliente aprobada el 31 de julio de 2026; prueba de latencia `V4` diferida.

El buffer `OwnedWeaponState` pasa a ser la fuente de verdad para la munición. Tanto el servidor autoritativo como la predicción del cliente local buscan la entrada indicada por `EquippedWeaponState`, comprueban que tenga al menos una unidad y descuentan directamente allí. La operación común normaliza cualquier valor no positivo a cero, nunca crea armas ausentes y no permite munición negativa.

Los campos heredados `PredictedPlayerGhost.EquippedWeaponID` y `CurrentAmmo` permanecen solamente como espejo temporal para HUD, animaciones y otros consumidores todavía no migrados. `ServerOwnedWeaponCompatibilitySystem` invirtió su dirección: ahora copia arsenal→campos heredados y ya no puede crear ni sobrescribir entradas del arsenal desde el estado viejo.

La recarga heredada se conserva durante este bloque para evitar mezclar F7.4 con la limpieza funcional F7.9. Mientras exista, su finalización también escribe en la entrada del arsenal; F7.9 retirará `R`, la autorrecarga y sus temporizadores.

La compilación externa de `Assembly-CSharp` finalizó con cero errores. La prueba manual debe confirmar consumo equivalente en host y cliente, HUD coherente, bloqueo del disparo al llegar a cero y reinicialización correcta tras respawn.

La validación manual Direct confirmó el funcionamiento esperado en host y cliente sin regresiones observadas. La prueba específica con latencia y pérdida simuladas permanece agrupada con la matriz `V4`.

#### WEAPON-SLOT-INPUT-001 — Solicitud numérica configurable

**Fecha:** 31 de julio de 2026.

**Bloque relacionado:** F7.5.

**Estado:** validado manualmente en Direct host/cliente el 31 de julio de 2026.

El contrato admite diez slots máximos. Las teclas principales y de teclado numérico `1`–`9` solicitan los slots equivalentes; `0` solicita el slot 10. `PlayerInput.RequestedWeaponSlot` usa cero como ausencia de solicitud y conserva un valor no nulo cuando varias actualizaciones renderizadas se acumulan dentro de un mismo tick.

`WeaponRegistry.ActiveWeaponSlotCount` permite habilitar entre 1 y 10 slots sin cambiar código, comandos de red ni definiciones de armas. Un slot activo puede no tener todavía un arma registrada: F7.5 transporta y registra la solicitud, mientras F7.6 será responsable de comprobar que el jugador haya desbloqueado ese slot antes de equiparlo.

El lector de input emite una línea `[Client][WeaponSlotInput]` únicamente en el flanco de pulsación. El servidor registra la recepción con `[Server][WeaponSlotInput]`, pero no modifica `EquippedWeaponState`. Las teclas por encima del límite activo se ignoran explícitamente.

La validación manual confirmó las teclas principal y numérica, un único evento por pulsación, ausencia de repetición al mantener, recepción del servidor, slots activos sin arma y filtrado al reducir `ActiveWeaponSlotCount`.

#### WEAPON-SLOT-EQUIP-001 — Equipamiento autoritativo de slots poseídos

**Fecha:** 31 de julio de 2026.

**Bloque relacionado:** F7.6.

**Estado:** validado manualmente en Direct host/cliente el 31 de julio de 2026.

Cuando llega una solicitud activa, el servidor busca el número de slot exclusivamente dentro del buffer `OwnedWeaponState` del jugador. Una definición presente en `WeaponRegistry` no basta para equipar: si el buffer no contiene el slot, se registra `[Server][WeaponSlotEquip] Ignored` y el estado no cambia.

Si la entrada existe, el servidor actualiza `EquippedWeaponState`, sus espejos heredados de ID/munición y cancela una recarga heredada que estuviera en curso solo cuando cambia realmente de arma. La munición vive en cada entrada y no se reinicia al alternar. El cliente propietario registra la confirmación replicada con `[Client][WeaponSlotEquip]`.

Para validar un cambio real antes de que existan pickups, `WeaponRegistry` incorpora una semilla explícita de desarrollo configurada en el slot 1. En Editor o Development Build, cada vida recibe temporalmente la pistola además del rifle inicial del slot 5; en builds de producción la rama no se compila. Esta semilla no es una regla de loadout y F7.8 deberá desactivarla o retirarla al convertir la pistola en el único arma inicial.

#### EDITOR-ITERATION-001 — Play Mode rápido conservando recarga de escena

**Fecha:** 31 de julio de 2026.

**Bloque relacionado:** optimización de flujo antes de F7.7.

**Estado:** validado manualmente en entradas consecutivas a Play Mode el 31 de julio de 2026.

La medición del último arranque mostró que el Editor principal empleó aproximadamente 57 segundos en recargar el dominio y 62 segundos en el refresco forzado asociado. La instancia adicional Player 2 empleó aproximadamente 97 segundos en recargar el dominio y 148 segundos en completar su refresco. Los assets bajo `Assets` ocupan aproximadamente 285 MB, por lo que la recarga de código y paquetes es el cuello de botella inmediato.

`EditorSettings` queda configurado como **Reload Scene Only**: Unity continúa destruyendo y reconstruyendo escenas, GameObjects, UI y componentes al entrar a Play, pero evita recargar todas las DLL cuando no hubo cambios de scripts. No se desactivó la recarga de escenas.

Antes de activar la opción se completó la limpieza de estado estático compatible con la infraestructura `ResetOnPlayMode` del template:

- `GameManager` descarta su instancia y cualquier `GameConnection` anterior.
- `GhostBridgeManager`, `WeaponManager` y `ActionFeed` descartan sus referencias singleton.
- `GameInput` deshabilita y destruye el `InputSystem_Actions` anterior antes de crear el de la sesión nueva.
- Los mundos NetCode, singletons GhostBridge, leaderboard, zonas de muerte y contadores que ya tenían reinicio explícito conservan su ruta existente.

La primera entrada después de modificar o recompilar scripts todavía puede realizar una recarga de dominio obligatoria. La medición válida debe hacerse en la segunda y tercera entrada consecutivas sin editar código entre ellas.

Prueba manual mínima:

1. Entrar a Play, llegar al menú, iniciar host Direct y salir de Play.
2. Repetir sin modificar scripts; confirmar el log `No Domain Reload: ... class(es) reset`, ausencia de errores de singleton o mundos eliminados y una reducción clara del tiempo.
3. Iniciar otra vez y comprobar input, cámara, disparo, cambio de arma, munición, reloj y estadísticas desde cero.
4. En el siguiente control de dos jugadores, repetir una entrada adicional con Player 2 y comprobar conexión, un único mensaje de join y ausencia de estado heredado.

Si aparece estado persistente entre ejecuciones, el cambio es reversible restaurando **Reload Domain and Scene** mientras se identifica el campo estático que falte reiniciar.

#### WEAPON-PRESENTATION-001 — Arma equipada visible sin cambiar de prefab de jugador

**Fecha:** 1 de agosto de 2026.

**Bloque relacionado:** F7.7.

**Estado:** intento reemplazado por `WEAPON-VIEWMODEL-001`; no cerrar F7.7 con esta ruta.

La prueba manual confirmó que `EquippedWeaponId`, retícula y audio reaccionaban correctamente, pero la referencia provisional de escopeta asignada a la pistola fue deserializada como nula. El log informó `visual=Pfb_assaultRifle (fallback)` y nunca cambió el modelo. Además, sustituir solo la malla dentro del rig del rifle no ofrece una base apropiada para animaciones 1P específicas. La implementación se conserva únicamente como antecedente de diagnóstico y se sustituye por viewmodels completos.

#### WEAPON-VIEWMODEL-001 — Viewmodel 1P por arma y world model 3P compartido

**Fecha:** 2 de agosto de 2026.

**Bloque relacionado:** F7.7A–F7.7C.

**Estado:** validado manualmente el 5 de agosto de 2026 con las cinco armas en primera y tercera persona.

Se conserva un solo `PlayerGhost` de red. `WeaponData.FirstPersonViewModelPrefab` referencia un componente `WeaponViewModel` en un prefab owner-only que contiene brazos, un arma, Animator y `MuzzlePoint`. `ThirdPersonWorldModelPrefab` referencia únicamente el modelo que se adjunta al socket de la mano del rig 3P compartido. Ninguna representación visual contiene autoridad, munición, daño, colliders de gameplay ni componentes NetCode.

`PlayerGhost` observa exclusivamente el `EquippedWeaponState` replicado. La primera vez que se equipa un ID, instancia su representación y la guarda por `WeaponId`; los cambios posteriores desactivan el modelo anterior y reactivan el ya cacheado. El propietario crea viewmodels 1P; los proxies crean world models 3P. Mientras una definición no tenga viewmodel, se mantienen los brazos/rifle heredados como fallback para permitir una migración gradual. La caché visual no concede ownership y nunca permite equipar un slot que el servidor haya rechazado.

`WeaponViewModel` centraliza el Animator activo y el origen del fogonazo. `FirstPersonController` deja de depender permanentemente del Animator serializado en el player y puede recibir el Animator del viewmodel activo. El contrato común obligatorio y deliberadamente pequeño es `Shoot` (trigger), `IsShooting` (bool) y `Equip` (trigger). Los viewmodels no necesitan parámetros de locomoción, salto o aterrizaje: sus brazos solo representan pose, equipamiento y disparo. El controlador conserva esas animaciones en los rigs heredados que sí las implementen, pero comprueba la presencia de cada parámetro antes de utilizarlo. Un solo `EventHandler` permanece en la raíz del prefab base como puente para los sonidos de paso generados por movimiento; no necesita repetirse en el mismo GameObject de cada Animator. El daño, la munición y la cadencia continúan dependiendo del servidor y de `LastShotTick`, nunca de Animation Events.

##### Autoría de `VM_Arms_Base`

El prefab base contiene solo lo compartido:

```text
VM_Arms_Base
├─ WeaponViewModel
├─ EventHandler
└─ Armature_1P
   ├─ Animator
   ├─ malla y esqueleto de brazos
   └─ WeaponSocket
```

No contiene cámara, AudioListener, player controller, colliders, scripts de daño ni arma. Como punto inicial compatible con el prefab actual, `Armature_1P` usa posición local `(0, -3.15, 0)`, escala `(2, 2, 2)` y rotación Y aproximada `7.648°`; estos valores son tuning visual, no contrato de código.

##### Autoría de una nueva arma 1P

1. Crear un **Prefab Variant** de `VM_Arms_Base`, por ejemplo `VM_Rifle`.
2. Abrir la variante en Prefab Mode y colocar el modelo bajo `WeaponSocket`.
3. Crear `MuzzlePoint` en la boca del cañón y asignarlo al componente `WeaponViewModel`.
4. Asignar el Animator Controller del arma. Puede reutilizar el controlador base o un override/controlador propio, pero debe conservar `Shoot`, `IsShooting` y `Equip` con sus tipos correctos.
5. Crear o editar `Equip`, pose/idle y `Shoot` desde la ventana Animation. No existe animación de recarga en el diseño objetivo.
6. Arrastrar el componente `WeaponViewModel` del prefab al campo `First Person View Model Prefab` de su `WeaponData`.
7. Asignar el prefab de arma sin brazos a `Third Person World Model Prefab` y el visual de suelo a `Pickup Visual Prefab` cuando F8 lo requiera.

El proyecto ya incluye `Armature_1P_Rifle.controller`, `Armature_1P_Shotgun.controller` y sus equivalentes 3P. Se pueden usar como referencia o transición, pero no vuelven a representar clases de jugador.

Prueba manual mínima:

1. Sin viewmodels asignados, iniciar Direct host y confirmar `viewModel=legacy-rifle fallback` sin regresiones de cámara, movimiento o disparo.
2. Crear y asignar `VM_Rifle`; al iniciar debe registrarse `cache=created` y el rifle heredado no debe quedar visible por debajo.
3. Crear una segunda variante provisional; alternar `1`/`5` y comprobar `created` solo la primera vez y `reused` después.
4. Confirmar que el Animator activo recibe movimiento, salto, aterrizaje y un `Shoot` por disparo aceptado.
5. En Direct 2P, comprobar que cada proxy alterna los modelos 3P sin cambiar de pose, recrear al jugador ni duplicar modelos.

#### DEVELOPMENT-ARSENAL-001 — Catálogo de cinco armas y concesión temporal

**Fecha:** 5 de agosto de 2026.

**Bloques relacionados:** corrección de migración de IDs, F7.7 y F7.8.

**Estado:** validado manualmente el 5 de agosto de 2026 en slots 1–5 y desde la vista de un jugador externo.

El mapa canónico queda fijado como pistola `0/slot 1`, subfusil `1/slot 2`, escopeta `2/slot 3`, fusil `3/slot 4` y sniper `4/slot 5`. El orden de elementos dentro de `WeaponRegistry` no decide el arma inicial: cada vida solicita explícitamente `WeaponIds.Pistol` y usa su munición inicial configurada.

`WeaponRegistry.EnableDevelopmentGrantAllWeapons` concede, solo en Editor o Development Build, todas las definiciones registradas cuyos slots estén activos. Esta opción tiene prioridad sobre la semilla individual `EnableDevelopmentOwnedWeaponSeed`, que puede mantenerse para pruebas focalizadas pero debe quedar desactivada mientras se prueban las cinco armas. Ninguno de los dos mecanismos se compila como regla de loadout en una build de producción.

La prueba de cierre consiste en guardar las cinco referencias del registry, activar `Enable Development Grant All Weapons`, iniciar una vida nueva y comprobar las teclas 1–5, munición independiente, viewmodels 1P, world models 3P y un log `[Server][WeaponGrantAll]` con `owned=5`. Tras validar la presentación, se desactiva Grant All para recuperar el loadout objetivo de solo pistola.

También se protegió el diagnóstico de locomoción cuando `PlayerGhost` todavía existe pero su `GhostGameObject` aún no fue enlazado; esa ventana de inicialización ya no debe producir `NullReferenceException` al consultar el rol.

#### COMBAT-CATALOG-001 — Catálogo final exclusivamente hitscan

**Fecha:** 5 de agosto de 2026.

**Estado:** decisión de alcance confirmada.

El catálogo final contiene exactamente cinco armas: pistola, subfusil, escopeta, fusil y sniper. Pistola, subfusil, fusil y sniper usan hitscan simple; la escopeta usará varias trazas hitscan dispersas y nunca un proyectil físico. Se descartan lanzacohetes, lanzagranadas, granadas y cualquier otra arma con proyectiles simulados en vuelo.

La infraestructura de proyectiles heredada del template no se elimina durante un bloque de combate. Primero se termina y valida el catálogo hitscan; después se auditan sus dependencias y se retiran código, ghosts y assets exclusivos en lotes pequeños. Hasta entonces, `WeaponType.Projectile` y los campos serializados asociados pueden permanecer como compatibilidad sin formar parte del diseño objetivo.

## 2. Reglas de ejecución

### 2.1 Tamaño de un bloque

Un bloque debe cambiar un solo contrato observable. Puede tocar varios archivos cuando cliente, servidor y datos son las tres caras inevitables de esa misma regla, pero no debe incorporar una segunda mecánica “porque está cerca”.

Ejemplos:

- Cambiar el modelo replicado de score es un bloque.
- Hacer que una muerte ambiental sume `Accidente` es otro.
- Cambiar el scoreboard para mostrar el nuevo modelo es otro.

### 2.2 Tipos de bloque

- **Diagnóstico:** agrega observabilidad o reproduce un problema; todavía no promete corregirlo.
- **Contrato:** incorpora datos, authoring o una interfaz mínima sin cambiar todavía el gameplay. Se valida por compilación, baking, Inspector y ausencia de regresiones.
- **Corte vertical:** entrega una conducta que ya puede probarse jugando de extremo a extremo.
- **Integración:** conecta dos sistemas ya construidos, por ejemplo rematch y reset de pickups.
- **Limpieza:** elimina una ruta reemplazada después de verificar que ya no tiene consumidores.
- **Decisión:** no agrega funcionalidad; determina si se abre o no una migración de alto costo.

Una tarea de contrato no necesita una mecánica falsa para demostrar que funciona. Su primera prueba funcional queda indicada como “validación heredada” en el corte vertical que la consume.

### 2.3 Cierre obligatorio de cada bloque

Cada bloque debe terminar con:

- Unity sin errores de compilación ni baking nuevos.
- Revisión de consola desde un arranque limpio.
- Prueba manual indicada en el bloque.
- Confirmación de que host y cliente siguen conectando por IP directa cuando se tocó red, ghosts, escenas o arranque.
- Una nota breve con resultado, valores usados y regresiones observadas.
- Un cambio versionado y reversible antes de comenzar el bloque siguiente.

### 2.4 Matrices manuales reutilizables

No todos los bloques requieren todas las matrices:

| ID | Matriz | Alcance |
|---|---|---|
| `V0` | Arranque limpio | Abrir proyecto, compilar, entrar a menú y revisar consola |
| `V1` | Direct 2P | Host + un cliente por IP/puerto; entrar, jugar, morir y desconectar |
| `V2` | Movimiento local | Caminar, bordes, rampas, salto, doble salto, dash y aterrizaje |
| `V3` | Caída larga | Caídas desde varias alturas, junto a pared y lejos de paredes; observar velocidad y pasos |
| `V4` | Predicción | Repetir mecánica con latencia y pérdida simuladas; buscar rubber-banding o doble evento |
| `V5` | Partida completa | Inicio, score, muerte, respawn, fin por tiempo y resultado |
| `V6` | Direct 4P | Host + tres clientes; scoreboard, muertes simultáneas y desconexión |
| `V7` | Capacidad 8P | Hasta ocho conexiones, solo en hitos indicados; CPU, colas y estabilidad |

## 3. Dependencias generales

```text
Estabilidad de caída
  └─ Jugador único
      ├─ Dash y plataformas
      ├─ Conexión/configuración de partida
      │   └─ Score, resultado y rematch
      └─ Arsenal por slots
          ├─ Pickups de armas y drops
          ├─ Packs de salud
          └─ Catálogo hitscan de cinco armas
              └─ Retiro del prototipo de proyectiles heredado

Todos los sistemas estables
  └─ Capacidad 4/8, limpieza de Relay/assets y cosmética
```

La conexión y el score pueden avanzar en paralelo conceptualmente, pero al implementar se recomienda mantener un único bloque activo para que una regresión tenga un origen claro.

---

## 4. Fase 0 — Baseline y capacidad real

### F0.1 — Registrar baseline manual

**Tipo:** diagnóstico.

**Alcance:** ejecutar `V0`, `V1`, `V3` y `V5` sin cambiar código. Registrar pasos exactos para reproducir el frenado de caída, repetición de pasos, resultado actual y respawn.

**Cierre:** existe una ficha breve con versión, escena, altura aproximada, host/cliente afectado, latencia y errores de consola.

**No incluye:** corregir fallos encontrados.

### F0.2 — Probar concurrencia actual con cuatro jugadores

**Tipo:** diagnóstico.

**Dependencia:** F0.1.

**Alcance:** ejecutar `V6` con el proyecto intacto. Revisar spawnpoints, joins, leaderboard, tráfico y errores. La prueba determina dificultad real; no se optimiza todavía.

**Cierre:** se confirma si el baseline ya admite cuatro jugadores y se documentan límites observados. El diseño continúa sin supuestos exclusivos de 2P.

**No incluye:** probar ocho jugadores ni cambiar límites 32/4/1000.

---

## 5. Fase 1 — Caída, suelo y pasos

Esta fase es prioritaria porque el fallo actual contamina cualquier prueba posterior de movimiento.

### F1.1 — Telemetría temporal de locomoción

**Tipo:** diagnóstico.

**Estado:** implementado el 24 de julio de 2026; evidencia registrada en MOV-001.

**Alcance:** agregar un modo de desarrollo que registre solamente transiciones relevantes: tick, posición Y, velocidad vertical, `MovementType`, resultado del ground probe, normal, distancia y `CollisionFlags` de `CharacterController.Move`.

**Cierre:** `V3` permite identificar el tick exacto del frenado y si coincide con un cambio falso a `Standing`, contacto lateral, reconciliación u otra causa.

**No incluye:** cambiar gravedad, probe o audio. La telemetría debe poder desactivarse y no inundar logs cada frame.

### F1.2 — Separar diagnóstico de audio y física

**Tipo:** diagnóstico.

**Dependencia:** F1.1.

**Alcance:** registrar cuándo se solicita un paso, velocidad horizontal usada, estado de movimiento y si la ejecución pertenece a simulación final/presentación o a una repetición de predicción.

**Cierre:** queda demostrado si los pasos repetidos provienen de igualdad exacta de posición, de falsa condición de suelo, de replay predictivo o de más de una causa.

**No incluye:** modificar todavía la detección de suelo.

### F1.3 — Corregir el disparador de pasos

**Tipo:** corte vertical.

**Dependencia:** F1.2.

**Alcance:** reemplazar la comparación exacta X/Z por un umbral de velocidad o distancia horizontal; emitir pasos solo desde la capa apropiada de presentación y solo en suelo válido.

**Cierre:** en `V2` y `V3`, quedarse quieto tras aterrizar no reproduce pasos; caminar sí mantiene cadencia normal; saltar y caer no duplica eventos.

**No incluye:** cambiar clips, mezcla, volumen ni ground probe.

### F1.4 — Definir un único contrato de suelo caminable

**Tipo:** contrato.

**Dependencia:** F1.1.

**Alcance:** definir en un solo lugar capas válidas, normal mínima/slope, distancia de apoyo y diferencia entre suelo, pared y techo. Resolver la duplicación actual de `GroundedOffset` sin cambiar todavía todo el movimiento.

**Cierre:** prefab y authoring exponen una sola fuente de datos; baking y `V0` pasan.

**Validación heredada:** F1.5.

### F1.5 — Reemplazar la clasificación de suelo

**Tipo:** corte vertical.

**Dependencia:** F1.4.

**Estado parcial:** F1.5a implementa la reconciliación de contacto válido de `Move` y la separación física entre mundos. El rediseño completo del probe continúa pendiente.

**Alcance:** corregir origen, radio/distancia y filtrado por normal del probe; combinarlo de forma explícita con `CollisionFlags.Below` cuando corresponda. Una pared o borde lateral no puede llevar de `Falling` a `Standing`.

**Cierre:** `V2`, `V3` y `V4`; la velocidad no se resetea en el aire, las rampas válidas cuentan como suelo y las paredes no recargan habilidades.

**No incluye:** retocar valores de gravedad o velocidad terminal.

### F1.6 — Validar geometría del `CharacterController`

**Tipo:** corte vertical de tuning.

**Dependencia:** F1.5.

**Alcance:** revisar `center`, `height`, `radius`, `skinWidth`, `stepOffset` y `slopeLimit`, incluida la desviación Z actual del centro. Cambiar un grupo coherente de valores y registrar antes/después.

**Cierre:** `V2` no presenta enganches, escalado de paredes, hover ni jitter; `V3` sigue estable.

**No incluye:** migrar a otro tipo de controlador.

### F1.7 — Validar gravedad y terminal a grandes alturas

**Tipo:** corte vertical de tuning.

**Dependencia:** F1.6.

**Alcance:** comprobar aceleración monótona, clamp terminal, colisión con suelo a alta velocidad y transiciones al aterrizar. Ajustar gravedad/terminal solamente después de verificar la lógica.

**Cierre:** gráfico o registro manual demuestra que la velocidad solo cambia por gravedad, terminal, salto, dash, jump pad o impacto de suelo; no hay frenado intermedio.

**No incluye:** daño de caída.

### F1.8 — Puerta de decisión del controlador

**Tipo:** decisión.

**Dependencia:** F1.7.

**Regla:** conservar `CharacterController` si supera `V2`, `V3` y `V4`. Abrir una investigación separada de migración únicamente si queda un fallo fundamental reproducible que no provenga del probe, tuning o predicción.

**Cierre:** decisión escrita con evidencia. Una eventual migración se planifica aparte; nunca se mezcla con F1.5–F1.7.

---

## 6. Fase 2 — Un jugador de gameplay para todos

### F2.1 — Igualar temporalmente los prefabs actuales

**Tipo:** limpieza preparatoria.

**Dependencia:** F1.8.

**Estado:** cerrado el 24 de julio de 2026 sin prueba A/B; reemplazado por PLAYER-002.

**Alcance:** alinear velocidad, collider, gravedad, salto y dash entre Rifle y Shotgun mientras todavía existan ambos.

**Cierre:** `V1` confirma que elegir cualquiera no cambia movilidad.

**No incluye:** eliminar selector ni cambiar armas.

### F2.2 — Elegir y sanear el prefab canónico

**Tipo:** contrato.

**Dependencia:** F2.1.

**Estado:** validado el 24 de julio de 2026; Rifle es la base canónica temporal (registro PLAYER-002).

**Alcance:** elegir un único prefab de jugador como base de gameplay. Documentar qué objetos son cuerpo, cámara, brazos y arma temporal.

**Cierre:** el prefab canónico funciona en `V1` sin depender de referencias exclusivas del otro.

### F2.3 — Hacer que el servidor siempre cree el prefab canónico

**Tipo:** corte vertical.

**Dependencia:** F2.2.

**Estado:** validado el 24 de julio de 2026 en `V1` Direct 2P (registro PLAYER-002).

**Alcance:** quitar la decisión de clase de la ruta de spawn del servidor, manteniendo temporalmente el arma del prefab elegido.

**Cierre:** dos y cuatro jugadores nacen con idéntico prefab y estadísticas en `V1`/`V6`.

**Integración:** `CharacterIndex` se retiró inmediatamente después como parte de F2.4 dentro de PLAYER-002.

### F2.4 — Retirar la selección de clase de UI y red

**Tipo:** limpieza.

**Dependencia:** F2.3.

**Estado:** validado el 24 de julio de 2026 en menú y `V1` Direct 2P (registro PLAYER-002).

**Alcance:** eliminar control visual, valor persistido, RPC/campo de join y ramas que ya no tengan consumidor.

**Cierre:** nombre y conexión siguen funcionando; no quedan decisiones Rifle/Shotgun en menú ni spawn.

### F2.5 — Retirar el segundo prefab como ruta jugable

**Tipo:** limpieza.

**Dependencia:** F2.4.

**Estado:** validado el 24 de julio de 2026 tras rebaking y `V1` Direct 2P (registro PLAYER-002).

**Alcance:** eliminar referencias de managers y baking al segundo prefab. Conservar sus modelos, animaciones o armas si serán reutilizados.

**Cierre:** `V0`, `V1` y `V6`; no hay referencias faltantes.

---

## 7. Fase 3 — Dash, sprint y plataformas

### F3.1 — Introducir el evento `Dash` en el comando de input

**Tipo:** contrato.

**Dependencia:** F2.5.

**Estado:** implementado el 27 de julio de 2026; pendiente de validación `V4`.

**Alcance:** representar el flanco de `Shift` como solicitud de dash replicable una vez por pulsación.

**Cierre:** input se replica una vez por pulsación bajo `V4`.

### F3.2 — Desactivar sprint como regla de movimiento

**Tipo:** corte vertical.

**Dependencia:** F3.1.

**Estado:** validado manualmente el 27 de julio de 2026.

**Alcance:** `Shift` deja de cambiar velocidad; queda una única velocidad horizontal base.

**Cierre:** `V2` confirma que mantener `Shift` no acelera y que caminar sigue predicho correctamente.

### F3.3 — Construir el buffer de composición del dash

**Tipo:** contrato predicho.

**Dependencia:** F3.2.

**Estado:** validado manualmente junto con F3.4 el 27 de julio de 2026.

**Alcance:** almacenar solicitud, ventana configurable y dirección acumulada. Aceptar dirección→Shift y Shift→dirección; permitir segunda tecla durante el buffer.

**Cierre:** telemetría manual distingue cancelación sin dirección, cardinal y diagonal. Todavía no aplica impulso.

**Validación heredada:** F3.4.

### F3.4 — Ejecutar dash normalizado en ocho direcciones

**Tipo:** corte vertical.

**Dependencia:** F3.3.

**Estado:** validación `V2` aprobada el 27 de julio de 2026; `V4` diferida.

**Alcance:** convertir el input reunido a ocho direcciones, normalizar diagonales y fijar la dirección al comenzar.

**Cierre:** `V2`/`V4`; cardinal y diagonal recorren la misma distancia, no hay doble activación y no se corrige trayectoria durante el impulso.

### F3.5 — Aplicar carga única y cancelación de caída

**Tipo:** corte vertical.

**Dependencia:** F3.4.

**Estado:** validación `V2` aprobada el 27 de julio de 2026; `V4` diferida.

**Alcance:** consumir una carga, impedir segundo dash aéreo, restaurar al suelo, cancelar velocidad descendente y aplicar impulso vertical.

**Cierre:** matriz de suelo/aire/caída/doble salto en `V2` y `V4`.

### F3.6 — Eliminar doble tap y restos de sprint

**Tipo:** limpieza.

**Dependencia:** F3.5.

**Estado:** búsqueda estática y validación `V2` aprobadas el 27 de julio de 2026; `V1` se conserva como regresión futura.

**Alcance:** retirar timers, campos, ramas y bindings que solo sostenían doble tap o sprint.

**Cierre:** búsqueda estática sin consumidores y `V1`/`V2` sin regresiones.

### F3.7 — Authoring direccional del jump pad

**Tipo:** contrato.

**Dependencia:** F3.6.

**Estado:** implementado el 27 de julio de 2026; pendiente de validación en Inspector.

**Alcance:** agregar dirección 3D visible mediante un transform/flecha y potencia configurable, con una única fuente de datos en el `JumpPad`.

**Cierre:** rotar `LaunchDirection` en Inspector cambia el vector mostrado sin inclinar el collider.

**Validación heredada:** F3.8.

### F3.8 — Aplicar lanzamiento 3D

**Tipo:** corte vertical.

**Dependencia:** F3.7.

**Estado:** implementado el 27 de julio de 2026; pendiente de validación `V2`/`V4`.

**Alcance:** reemplazar la velocidad actual por el vector 3D configurado, una vez por entrada al trigger y de forma equivalente en cliente/servidor.

**Cierre:** plataformas verticales y anguladas funcionan en `V2`/`V4` sin activaciones repetidas.

### F3.9 — Recargar habilidades al lanzar

**Tipo:** corte vertical.

**Dependencia:** F3.8.

**Estado:** implementado el 27 de julio de 2026; pendiente de validación `V2`/`V4`.

**Alcance:** restaurar doble salto y dash como parte explícita del evento de jump pad.

**Cierre:** consumir ambas cargas antes de entrar y comprobar que pueden volver a usarse tras el lanzamiento.

---

## 8. Fase 4 — Conexión directa y configuración de partida

### F4.1 — Crear `ServerMatchConfig`

**Tipo:** contrato replicado.

**Dependencia:** F2.5.

**Estado:** validado manualmente el 27 de julio de 2026 en conexión Direct 2P.

**Alcance:** fuente única validada por servidor con `DurationSeconds`, `RespawnDelaySeconds` y `MaxPlayers`. Defaults: 300 s, 5 s y techo 8.

**Cierre:** baking/arranque correcto y clientes reciben valores; comportamiento todavía conserva defaults.

### F4.2 — Alimentar el reloj desde la configuración

**Tipo:** corte vertical.

**Dependencia:** F4.1.

**Estado:** validado manualmente el 27 de julio de 2026 con una duración abreviada.

**Alcance:** eliminar la lectura fija de 300 s del prefab para el inicio de partida.

**Cierre:** valores 120/300/600 finalizan correctamente en una prueba abreviada controlada.

### F4.3 — Alimentar respawn y UI desde la configuración

**Tipo:** corte vertical.

**Dependencia:** F4.1.

**Estado:** validado manualmente el 28 de julio de 2026 con valores distintos del default.

**Alcance:** reemplazar las dos constantes de 5 s por el valor autoritativo y su presentación.

**Cierre:** servidor y contador visual coinciden con al menos dos valores manuales.

### F4.4 — Rediseñar popup de host directo

**Tipo:** corte vertical UI.

**Dependencias:** F4.2 y F4.3.

**Estado:** validado manualmente el 28 de julio de 2026.

**Alcance:** UI Toolkit con puerto, selector 2/5/10 minutos y botón `Iniciar como host`; enviar valores a la ruta de creación directa.

**Cierre:** las tres duraciones producen una configuración válida; texto deja claro que se inicia como host directo.

### F4.5 — Simplificar unión por IP

**Tipo:** corte vertical UI.

**Dependencia:** F4.4.

**Estado:** omitido por decisión de alcance el 28 de julio de 2026; la interfaz actual es suficiente para esta etapa.

**Alcance:** pantalla única con IP, puerto y `Conectar`; validación local de formato y mensaje breve sobre red local/virtual compartida.

**Cierre:** `V1` usando loopback y una IP de red; errores inválidos se muestran sin iniciar una conexión rota.

### F4.6 — Retirar Relay de la navegación visible

**Tipo:** limpieza de UI.

**Dependencia:** F4.5.

**Estado:** validado manualmente el 28 de julio de 2026.

**Alcance:** eliminar botones/pantallas de sesión Relay del flujo normal. No desinstalar paquetes todavía.

**Cierre:** desde el menú solo se puede iniciar host directo o conectar por IP.

### F4.7 — Normalizar límites de jugadores

**Tipo:** contrato/configuración.

**Dependencia:** F4.1.

**Estado:** validado manualmente el 28 de julio de 2026.

**Alcance:** reconciliar valores actuales 32, 4 y reservas para 1000 con techo 8, sin optimizar gameplay.

**Cierre:** `V6`; conexiones 5–8 quedan permitidas por arquitectura aunque su validación de carga completa sea posterior.

---

## 9. Fase 5 — Score, scoreboard y resultado

### F5.1 — Migrar el modelo replicado de score

**Tipo:** contrato replicado.

**Dependencia:** F4.1.

**Estado:** validado manualmente el 28 de julio de 2026.

**Alcance:** cada fila conserva identidad y pasa a exponer `Kills` y `Accidents`; `Points` se calcula de forma inequívoca como diferencia.

**Cierre:** host y cliente reciben filas consistentes; no se cambia aún la atribución de muertes.

### F5.2 — Registrar kills de jugador

**Tipo:** corte vertical.

**Dependencia:** F5.1.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

**Alcance:** una muerte acreditada incrementa solo `Kills` del atacante; no modifica accidentes.

**Cierre:** prueba 2P con varias eliminaciones y respawns; puntos reflejan kills.

### F5.3 — Registrar accidentes ambientales

**Tipo:** corte vertical.

**Dependencia:** F5.2.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

**Alcance:** zona de muerte/suicidio suma `Accidents` al jugador muerto sin borrar kills acumuladas.

**Cierre:** jugador con 2 kills y 1 accidente conserva 2 kills y muestra 1 punto.

### F5.4 — Actualizar scoreboard de `Tab`

**Tipo:** corte vertical UI.

**Dependencia:** F5.3.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

**Alcance:** columnas Nombre, Puntos, Kills y Accidentes; orden principal por Puntos descendente. Un criterio secundario puede estabilizar el orden visual, pero no decide resultado.

**Cierre:** `Tab` mantenido muestra/oculta tabla y los valores coinciden en todos los clientes.

### F5.5 — Resolver victoria, derrota y empate

**Tipo:** corte vertical.

**Dependencia:** F5.3.

**Estado:** validado manualmente el 28 de julio de 2026 en Direct 2P.

**Alcance:** clasificar por puntos al finalizar: líder único gana; líderes igualados reciben empate; resto pierde; sin overtime.

**Cierre:** probar líder único, empate 2P, empate parcial 3/4P y jugadores debajo del empate.

### F5.6 — Componer pantalla final con scoreboard permanente

**Tipo:** corte vertical UI.

**Dependencias:** F5.4 y F5.5.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

**Alcance:** resultado personal arriba y tabla final siempre visible debajo. `Tab` no debe ocultarla durante `Finished`.

**Cierre:** `V5`/`V6`; input de gameplay permanece congelado y los datos no cambian.

### F5.7 — Agregar salida explícita al menú

**Tipo:** corte vertical UI.

**Dependencia:** F5.6.

**Estado:** validado manualmente como host individual; regresión de salida iniciada por cliente aplazada.

**Alcance:** botón `Salir al menú` que desconecta limpiamente al jugador y restablece UI local.

**Cierre:** host y cliente pueden salir; salida de cliente no bloquea a los demás; salida del host termina la sesión de forma comprensible.

---

## 10. Fase 6 — Rematch dentro de la sesión

### F6.1 — Modelar voto autoritativo por jugador

**Tipo:** contrato replicado.

**Dependencia:** F5.7.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

**Alcance:** voto booleano asociado a una conexión elegible, aceptado solo en `Finished`; cambio idempotente.

**Cierre:** dos clientes pueden activar/cancelar y todos observan el conteo correcto.

**Validación heredada:** F6.4 aportará el primer consumidor visible para activar y cancelar el contrato sin introducir controles temporales.

### F6.2 — Calcular umbral dinámico

**Tipo:** corte vertical de servidor.

**Dependencia:** F6.1.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

**Alcance:** `max(2, ceil(0.51 × elegibles conectados))`; recalcular ante join/leave permitido en resultados.

**Cierre:** verificar manualmente 2→2, 3→2, 4→3 y 8→5; con una sola persona el rematch no arranca.

### F6.3 — Cuenta regresiva cancelable

**Tipo:** corte vertical.

**Dependencia:** F6.2.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

**Alcance:** iniciar 10 s al alcanzar umbral; cancelar si cae por debajo; servidor es autoridad sobre tiempo.

**Cierre:** activar, cancelar voto, desconectar votante y volver a alcanzar umbral sin contadores duplicados.

### F6.4 — UI del toggle y estado de rematch

**Tipo:** corte vertical UI.

**Dependencia:** F6.3.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

**Alcance:** toggle, votos actuales/requeridos y cuenta regresiva; reflejar confirmación autoritativa.

**Cierre:** cada cliente ve el mismo estado y puede desmarcar su voto.

### F6.5 — Reiniciar núcleo de partida

**Tipo:** integración.

**Dependencia:** F6.3.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

**Alcance:** transición `Finished → Restarting → Running`; resetear reloj, resultado, scores y votos de manera ordenada.

**Cierre:** segunda partida inicia sin score/tiempo heredados y puede finalizar normalmente.

**No incluye:** todavía pickups futuros.

### F6.6 — Reiniciar ciclo de vida de jugadores

**Tipo:** integración.

**Dependencia:** F6.5.

**Estado:** validado manualmente el 29 de julio de 2026 en Direct 2P.

**Alcance:** eliminar estados muertos/pendientes, reaparecer a todos con vida y estado inicial, limpiar inputs retenidos.

**Cierre:** nadie reaparece muerto, congelado o con una carga consumida; `V5` cubre dos partidas consecutivas.

### F6.7 — Definir gancho de reset para sistemas futuros

**Tipo:** contrato.

**Dependencia:** F6.6.

**Estado:** implementado; pendiente de validación de baking y replicación.

**Alcance:** evento/fase autoritativa que pickups, drops y proyectiles puedan consumir más adelante sin acoplarse a la UI de rematch.

**Cierre:** contrato documentado y sin consumidores ficticios. Cada sistema futuro tendrá su propia tarea de integración.

---

## 11. Fase 7 — Arsenal por slots y pistola inicial

### F7.1 — Extender la definición de arma

**Tipo:** contrato de datos.

**Dependencia:** F2.5.

**Estado:** carga del registry validada manualmente el 30 de julio de 2026; regresión `V1` completa pendiente.

**Alcance:** ID estable, slot, nombre, tipo de disparo, modo de gatillo, cadencia en segundos, daño, alcance, munición inicial/repetida/máxima y referencias de presentación. Mantener temporalmente campos viejos que aún tengan consumidores.

**Cierre:** registry carga datos viejos y nuevos sin romper `V1`.

**Validación heredada:** F7.4 y F7.8.

### F7.2 — Crear definición de pistola

**Tipo:** contrato de contenido.

**Dependencia:** F7.1.

**Estado:** carga del registry validada manualmente el 30 de julio de 2026.

**Alcance:** slot 1, hitscan semiautomático y valores provisionales. Puede reutilizar temporalmente un visual compatible; audio de pistola ya existe como candidato.

**Cierre:** asset válido y registrado, todavía sin cambiar spawn.

### F7.3 — Introducir `OwnedWeaponState`

**Tipo:** contrato replicado.

**Dependencia:** F7.1.

**Estado:** validado manualmente en Direct host/cliente el 30 de julio de 2026.

**Alcance:** buffer por jugador con `WeaponId`, `Slot` y `Ammo`, más `EquippedWeaponId`. Inicialmente reflejar el arma actual para no alterar comportamiento.

**Cierre:** buffer coherente en host/cliente durante spawn y respawn; el arma vieja todavía dispara.

### F7.4 — Consumir munición desde el arsenal

**Tipo:** corte vertical.

**Dependencia:** F7.3.

**Estado:** validación funcional Direct host/cliente aprobada el 31 de julio de 2026; prueba de latencia `V4` diferida.

**Alcance:** disparo autoritativo lee y descuenta la entrada equipada; bloquear a cero.

**Cierre:** munición replicada coincide después de disparar bajo `V4`; no hay valores negativos.

### F7.5 — Agregar comando de selección de slot

**Tipo:** contrato de input.

**Dependencia:** F7.3.

**Estado:** validado manualmente en Direct host/cliente el 31 de julio de 2026.

**Alcance:** números `1`–`9` producen la solicitud de su slot y `0` representa el slot 10. El límite activo es configurable entre 1 y 10. No envían GameObjects ni equipan localmente por autoridad propia.

**Cierre:** logs de desarrollo muestran un flanco por pulsación; slots no asignados no producen excepciones.

### F7.6 — Validar y equipar un slot desbloqueado

**Tipo:** corte vertical.

**Dependencias:** F7.4 y F7.5.

**Estado:** validado manualmente en Direct host/cliente el 31 de julio de 2026.

**Alcance:** servidor busca el slot en el buffer; cambia `EquippedWeaponId` si existe; ignora si no existe.

**Cierre:** con una semilla de desarrollo controlada se prueba cambio válido e inválido; la semilla no queda como regla de producción.

### F7.7 — Presentar el arma equipada en un solo prefab

**Tipo:** corte vertical visual.

**Dependencia:** F7.6.

**Estado:** completado y validado manualmente el 5 de agosto de 2026 con las cinco armas en 1P/3P.

**Alcance:** primera/tercera persona, animación, retícula y audio reaccionan a `EquippedWeaponId` sin cambiar prefab de jugador.

**Cierre:** dos armas de desarrollo pueden alternarse sin recrear jugador ni perder movimiento.

#### F7.7A — Contrato y caché de presentación

**Tipo:** contrato técnico.

**Estado:** implementado y validado con dos viewmodels 1P el 4 de agosto de 2026.

**Alcance:** `WeaponViewModel`, campos diferenciados 1P/3P, Animator intercambiable, caché por `WeaponId` y fallback heredado.

**Cierre:** compila, el juego conserva su presentación anterior sin viewmodels y los logs distinguen `fallback`, `created` y `reused`.

#### F7.7B — Crear el prefab base y las cinco variantes finales

**Tipo:** authoring visual en Unity.

**Dependencia:** F7.7A.

**Estado:** validado manualmente el 5 de agosto de 2026 con pistola, subfusil, escopeta, fusil y sniper: modelos, equip, disparo y cambio de arma funcionan sin recrear al jugador.

**Alcance:** `VM_Arms_Base` y una variante por cada arma final; configurar Animator, `WeaponSocket` y `MuzzlePoint`.

**Cierre:** el propietario alterna los cinco viewmodels y puede editar sus clips desde Animation sin tocar `PlayerGhost`.

#### F7.7C — Validar world models 3P

**Tipo:** integración visual Direct 2P.

**Dependencias:** F7.7A y F7.7B.

**Estado:** validado manualmente el 5 de agosto de 2026: un jugador externo ve correctamente los cinco world models y sus cambios de equipamiento/disparo.

**Alcance:** modelo de arma bajo el rig 3P compartido; misma pose/Animator para todas las armas; caché por jugador e ID.

**Cierre:** ambos clientes ven el cambio remoto, sin duplicados ni objetos de red adicionales.

#### F7.7D — Bloqueo autoritativo de disparo tras cambiar de arma

**Tipo:** regla de gameplay de servidor.

**Dependencia:** F7.6.

**Estado:** validado manualmente el 5 de agosto de 2026; configuración final elegida `0,6 s`.

**Alcance:** cuando el servidor acepta un cambio real de arma, inicia `PredictedPlayerGhost.WeaponSwitchLockoutRemaining` con el valor global `WeaponRegistry.WeaponSwitchLockoutSeconds`. El código conserva `0,2 s` como fallback para registries nuevos, pero el registry del juego queda configurado en `0,6 s` tras la prueba manual. El timer se replica y también participa en predicción; durante la ventana, servidor y propietario rechazan el disparo sin consumir munición. Solicitar el slot ya equipado no reinicia el timer y el valor `0` desactiva la regla. La retícula permanece gris mientras el bloqueo está activo. La animación `Swap` es exclusivamente visual: ni su duración, Exit Time ni Animation Events autorizan el disparo.

**Cierre:** la prueba con `2 s` confirmó retícula gris, ausencia de disparo/consumo y reinicio de la ventana al volver a cambiar. Se eligió `0,6 s` para gameplay. Disparar antes del límite no consume munición ni causa daño; al cumplirse, el primer tiro se acepta normalmente.

### F7.8 — Hacer que toda vida comience solo con pistola

**Tipo:** corte vertical.

**Dependencias:** F7.2 y F7.7.

**Estado:** implementado el 5 de agosto de 2026; pendiente de validación manual con Grant All desactivado.

**Alcance:** spawn/respawn inicializa buffer con pistola, munición inicial y slot 1 equipado.

**Cierre:** `V1` y varias muertes; ningún arma de una vida anterior permanece.

### F7.9 — Eliminar recarga del gameplay

**Tipo:** limpieza funcional.

**Dependencia:** F7.8.

**Estado:** implementado y validado manualmente el 5 de agosto de 2026.

**Alcance:** se retiraron el consumidor del input `R`, el flag enviado, la autorrecarga al llegar a cero, los timers/estado/ticks replicados, la animación/SFX activados por gameplay y el indicador `RELOADING` del HUD. Tras validar el comportamiento sin recarga, también se eliminaron de `WeaponData` y de los cinco assets finales `MagazineSize`, `ReloadTime` y `WeaponReloadSfx`. La acción generada `FPS/Reload`, el campo legacy de `EventHandler` y reglas USS sin consumidor se conservan hasta F12.4 para no regenerar inputs ni modificar prefabs en este bloque.

**Cierre:** disparar hasta 0 bloquea disparo; esperar o pulsar R no cambia munición.

### F7.10 — Adaptar HUD a munición total y slot

**Tipo:** corte vertical UI.

**Dependencia:** F7.9.

**Estado:** implementado y validado manualmente el 5 de agosto de 2026.

**Alcance:** el HUD muestra una única cifra de munición total, sin denominador de cargador, barra de progreso ni cambios cromáticos por cantidad restante. El valor usa tres dígitos mínimos (`000`, `002`, `023`) alineados a la derecha dentro de un marco fijo de `128×72 px`. Cada carácter vive en una celda centrada de `30 px`, de modo que `1`, `3` y `8` conservan el mismo avance horizontal aunque la fuente sea proporcional. Como representa el arma equipada, texto y borde usan el color `Available Weapon Slot Color`, mientras el marco completo usa `Available Weapon Slot Opacity`; ambos se actualizan en tiempo real desde `WeaponRegistry`. Los labels ocultos heredados de arma y reserva fueron retirados. En la parte inferior se genera una fila fija `01…05`: todos los marcos permanecen visibles durante la ronda y el equipado añade un borde inferior. Cada `WeaponData` expone `HudIcon` para asignar un sprite. Todos los iconos tienen `52 px` de alto y su ancho se calcula desde la proporción real del sprite; por tanto, cada marco adopta automáticamente el ancho de su arma. La composición horizontal es `padding + imagen + padding + número + padding`. Las opacidades y colores de los estados disponible/no disponible, junto al padding horizontal con mínimo de `5 px`, se configuran centralmente en la sección `Weapon Slot HUD` de `WeaponRegistry` y se aplican en tiempo real. La fila se oculta al mostrar el resultado final.

**Cierre:** asignar los cinco sprites; verificar que posesión y arma equipada actualizan la fila, y que consumo/cero coinciden con servidor.

**Corrección del 5 de agosto de 2026:** la primera versión intentaba llamar `GetSingletonEntity()` sobre una query que incluía el componente habilitable `GhostOwnerIsLocal`. Unity lanzaba `InvalidOperationException` antes de actualizar la posesión y todos los slots conservaban el aspecto no disponible. La entidad local ahora se obtiene desde el resultado filtrado de la query y la pertenencia se compara por el `WeaponId` estable del buffer replicado.

### F7.11 — Resetear arsenal en rematch

**Tipo:** integración.

**Dependencias:** F6.7 y F7.8.

**Estado:** cubierto estructuralmente por el reinicio de ciclo de vida de F6.7. El 5 de agosto de 2026 se validó manualmente que la munición vuelve al valor inicial tras rematch. Queda pendiente repetir la prueba con un arma adquirida después de F8.2 para confirmar también la pérdida del desbloqueo.

**Alcance:** el rematch destruye la entidad anterior del jugador junto con su buffer `OwnedWeaponState` y crea una nueva mediante `SpawnPlayerCharacter`; con las ayudas de desarrollo desactivadas, el nuevo buffer contiene únicamente pistola y munición inicial. Al reiniciar partida, ningún arma o munición de la ronda anterior debe persistir.

**Cierre:** dos partidas consecutivas no heredan arsenal.

---

## 12. Fase 8 — Pickups de armas y drops

### F8.1 — Authoring de spawnpoint de arma

**Tipo:** contrato.

**Dependencia:** F7.3.

**Estado:** gameplay validado manualmente en 1P el 5 de agosto de 2026. Antes de validar F8.5, el contrato se migró de entidad horneada a prefab híbrido regular para permitir composición visual manual; queda pendiente una regresión breve después de mover la instancia a `GameScene`.

**Alcance:** `WeaponPickupSpawnPoint` es un MonoBehaviour híbrido colocado como GameObject regular en `GameScene`, siguiendo el patrón ya usado por `JumpPad` y `DeathZone`. Expone únicamente `Weapon`, `Respawn Delay Seconds` y una referencia explícita `Visual Root`; el identificador de instancia no se configura manualmente. Cada peer calcula el mismo `PickupId` automático mediante un hash determinista de la ruta de la escena y de la ruta jerárquica con índices de hermanos. No se usa `GetInstanceID()` ni `string.GetHashCode()` porque no son estables entre procesos. Un `SphereCollider` trigger define el volumen y su gizmo azul. El servidor recorre el registro estático de instancias activas y mantiene disponibilidad/timer autoritativos; la disponibilidad visible continúa replicándose por `WeaponPickupStateEntry`. `Pfb_WeaponPickupSpawnPoint` contiene un hijo vacío `VisualRoot` listo para recibir y posicionar manualmente el modelo. No debe colocarse dentro de una SubScene porque allí Unity convertiría y retiraría el MonoBehaviour en runtime.

**Cierre:** una instancia regular registra su estado en servidor, adquisición/HUD siguen funcionando y host/cliente reciben las revisiones. La sincronización del `Visual Root` se cierra en F8.5.

### F8.2 — Adquisición inicial atómica

**Tipo:** corte vertical.

**Dependencia:** F8.1.

**Estado:** implementado y validado manualmente en 1P el 5 de agosto de 2026: desbloqueo, munición inicial, autoequipado y logs server/client correctos. La contención atómica 2P se agrupa con la validación de F8.3 para evitar otra carga multijugador aislada.

**Alcance:** el servidor recorre primero cada pickup disponible y después los jugadores dentro de su esfera. El primer jugador elegible agrega una única entrada al buffer `OwnedWeaponState`, recibe `min(InitialAmmo, MaxAmmo)`, autoequipa el arma, aplica el lockout configurado y cambia `Available` a `0` inmediatamente antes de continuar; así un segundo jugador no puede consumirlo en el mismo update. Si el jugador ya posee el arma, F8.2 no consume el pickup: la suma de munición repetida queda aislada para F8.3. `Development Grant All Weapons` quedó desactivado para que la prueba parta únicamente de la pistola.

**Cierre:** dos jugadores llegando casi simultáneamente no lo consumen dos veces; el ganador puede usar el slot.

**Validación preparada:** con el prefab como GameObject regular dentro de `GameScene`, acercarse con un jugador debe producir `[Server][WeaponPickup]`, autoequipar slot `02`, conceder la munición inicial del Subfusil y actualizar el HUD/cliente. La contención 2P puede agruparse con una prueba multijugador posterior.

### F8.3 — Pickup repetido y límite de munición

**Tipo:** corte vertical.

**Dependencia:** F8.2.

**Estado:** implementado y validado manualmente el 5 de agosto de 2026 junto con F8.4. La suma, el límite, la conservación del arma equipada y la no consumición al máximo funcionaron como estaba previsto.

**Alcance:** si ya posee el arma, el servidor suma `RepeatedPickupAmmo` y aplica `min(ammo + grant, MaxAmmo)` sin cambiar el arma equipada. Si el arma recogida sí era la equipada, también actualiza inmediatamente el espejo legacy de munición. Con munición máxima, grant cero o ausencia de beneficio real, no consume el pickup y lo deja disponible para otro jugador. El log `mode=repeated` registra munición anterior y final.

**Cierre:** probar arma equipada/no equipada, espacio parcial y munición máxima.

### F8.4 — Respawn del pickup de mapa

**Tipo:** corte vertical.

**Dependencia:** F8.3.

**Estado:** backend autoritativo y replicación implementados y validados manualmente el 5 de agosto de 2026. El temporizador, la espera hasta abandonar el volumen y las transiciones server/client funcionaron correctamente. Tras migrar el spawnpoint a GameObject regular se conserva la misma lógica; queda pendiente una regresión breve junto con F8.5.

**Alcance:** al consumir, el servidor inicia `RespawnDelaySeconds`; al vencer, el pickup solo vuelve a estar disponible cuando su esfera queda vacía, impidiendo ciclos automáticos si un jugador permanece encima. Cada spawnpoint obtiene automáticamente un `PickupId` estable para la versión actual del mapa. El registro local detecta y reporta cualquier colisión de hash entre dos rutas jerárquicas. El singleton replicado de partida publica un buffer `WeaponPickupStateEntry` con `PickupId`, `WeaponId`, `Available` y `Revision`; host y clientes registran cada transición. F8.5 consumirá este mismo contrato para ocultar/restaurar el modelo sin replicar animación por frame.

**Cierre:** host y clientes reciben las mismas revisiones de disponibilidad; un jugador dentro del volumen no fuerza consumos repetidos. La comprobación visual del modelo queda heredada por F8.5.

**Validación preparada:** consumir el Subfusil, permanecer dentro de la esfera más tiempo que el respawn y confirmar que no reaparece; salir del volumen debe producir `[Server][WeaponPickupRespawn]` y `[Client][WeaponPickupState] available=1`. Volver a entrar suma munición sin autoequipar si se había seleccionado otra arma. Con munición máxima no debe aparecer un nuevo consumo ni cambiar a `available=0`.

### F8.5 — Presentación del pickup

**Tipo:** corte vertical visual.

**Dependencia:** F8.4.

**Estado:** implementación automática descartada antes de probarse y reemplazada el 5 de agosto de 2026 por composición visual manual; pendiente preparar el primer prefab y validar dentro de Unity.

**Alcance:** cada prefab de pickup contiene un hijo `VisualRoot`. El diseñador coloca debajo el modelo deseado, ajusta manualmente posición, rotación y escala y asigna ese hijo al campo `Visual Root` del componente. Puede duplicar el prefab preparado para cada arma cambiando solamente `Weapon` y el contenido visual; el `PickupId` se obtiene automáticamente de la instancia colocada. El MonoBehaviour consulta `WeaponPickupStateEntry`: activa `VisualRoot` con `Available=1` y lo desactiva con `Available=0`. `WeaponPickupVisualPulse` se agrega al visual en runtime y aplica mediante `MaterialPropertyBlock` un pulso suave de brillo local; si el shader no expone `_BaseColor` ni `_Color`, usa un pulso mínimo de escala. Velocidad y brillo mínimo/máximo se configuran globalmente en `WeaponRegistry > Weapon Pickup Presentation`. Se eliminó `WeaponData.PickupVisualPrefab` y el sistema de instanciación/fallback automática porque duplicaban responsabilidades y quitaban control de placement.

**Cierre:** el modelo colocado manualmente se ve igual que en el prefab, pulsa suavemente, desaparece al consumir y reaparece sincronizado en host/cliente.

### F8.6 — Colocar spawnpoints reales

**Tipo:** contenido.

**Dependencia:** F8.5.

**Alcance:** duplicar los prefabs visuales preparados y hacer placement manual en mapa, un bloque por lote pequeño de armas/zonas. Los identificadores se generan automáticamente; la validación consiste en comprobar que no aparece ningún log de colisión y que cada transición replica un ID distinto.

**Cierre:** recorrido manual de mapa sin pickups embebidos, inaccesibles o superpuestos.

### F8.7 — Definir pickup dinámico de arma

**Tipo:** contrato replicado.

**Dependencia:** F8.2.

**Alcance:** payload `WeaponId + Ammo`, posición, tiempo de despawn y consumo único; sin respawn fijo.

**Cierre:** ghost/prefab bakea y puede instanciarse de forma controlada.

**Validación heredada:** F8.8 y F8.9.

### F8.8 — Crear drop al morir

**Tipo:** corte vertical.

**Dependencia:** F8.7.

**Alcance:** snapshot del arma equipada al morir; crear drop solo con munición > 0. La pistola se trata igual que cualquier arma equipada.

**Cierre:** pistol con balas genera drop; pistol o cualquier arma con 0 no lo genera; solo aparece un drop.

### F8.9 — Consumir drop dinámico

**Tipo:** corte vertical.

**Dependencia:** F8.8.

**Alcance:** desbloquear/autoequipar si no se poseía; sumar payload si ya se poseía; destruir una vez.

**Cierre:** probar ambos receptores y colisión simultánea.

### F8.10 — Despawn y reset de drops

**Tipo:** integración.

**Dependencias:** F8.9 y F6.7.

**Alcance:** destruir drops al vencer su tiempo y todos los restantes durante `Restarting`.

**Cierre:** no se acumulan drops y ninguno cruza a la siguiente partida.

### F8.11 — Resetear pickups fijos en rematch

**Tipo:** integración.

**Dependencias:** F8.4 y F6.7.

**Alcance:** todos los spawnpoints vuelven al estado inicial disponible al reiniciar.

**Cierre:** consumir justo antes del final y verificar disponibilidad al comenzar rematch.

---

## 13. Fase 9 — Packs de salud

### F9.1 — Authoring y estado de health pack

**Tipo:** contrato.

**Dependencia:** F4.1.

**Alcance:** cantidad de curación, respawn y disponibilidad autoritativa. Una instancia de prueba.

**Cierre:** baking/replicación sin aplicar todavía curación.

### F9.2 — Curación y consumo

**Tipo:** corte vertical.

**Dependencia:** F9.1.

**Alcance:** `min(hp + pack, maxHp)`; con vida máxima no consumir; con 99/100 y pack 30 consumir y quedar en 100.

**Cierre:** probar host/cliente, dos jugadores simultáneos y daño durante el mismo intervalo.

### F9.3 — Respawn y presentación

**Tipo:** corte vertical.

**Dependencia:** F9.2.

**Alcance:** ocultar/restaurar por timer y aplicar modelo/pulso local.

**Cierre:** disponibilidad idéntica para todos.

### F9.4 — Placement y rematch

**Tipo:** integración/contenido.

**Dependencias:** F9.3 y F6.7.

**Alcance:** colocar packs en lotes pequeños y restaurarlos en `Restarting`.

**Cierre:** recorrido manual y dos partidas consecutivas.

---

## 14. Fase 10 — Catálogo de combate

El catálogo está cerrado en cinco armas. Esta fase no agrega armas nuevas: consolida sus arquetipos de disparo y luego ajusta cada definición de forma aislada.

### F10.1 — Consolidar hitscan semiautomático

**Tipo:** corte vertical.

**Dependencia:** F7.10.

**Alcance:** pistola como referencia: un disparo por click, cadencia, alcance, daño, munición y feedback predicho.

**Cierre:** click mantenido no repite; impactos y consumo coinciden bajo `V4`.

### F10.2 — Agregar gatillo automático

**Tipo:** corte vertical.

**Dependencia:** F10.1.

**Alcance:** modo de gatillo en datos y repetición a cadencia mientras se mantiene click.

**Cierre:** una definición de prueba automática dispara a cadencia estable sin superar validación de servidor.

### F10.3 — Consolidar las armas hitscan una por una

**Tipo:** contenido.

**Dependencia:** F10.2.

**Alcance por bloque:** una sola arma entre subfusil, fusil o sniper; comportamiento semiautomático/automático, definición, visual, sonido y tuning. No se agregan más slots ni armas.

**Cierre por arma:** spawn, pickup, selección, disparo, munición, muerte/drop y respawn.

### F10.4 — Dispersión determinista de escopeta

**Tipo:** contrato de combate.

**Dependencia:** F10.1.

**Alcance:** cantidad de pellets, cono, semilla/patrón, alcance y daño por pellet. Servidor genera resultado reproducible.

**Cierre:** mismo input/semilla produce mismos rayos; no aplica aún VFX completo.

### F10.5 — Presentación de escopeta

**Tipo:** corte vertical.

**Dependencia:** F10.4.

**Alcance:** trazas, impactos y feedback usan el patrón validado; un click consume una unidad de munición.

**Cierre:** prueba a varias distancias, múltiples objetivos y latencia.

### F10.6 — Decidir compensación de lag hitscan

**Tipo:** decisión.

**Dependencia:** catálogo hitscan jugable.

**Alcance:** medir experiencia bajo latencia prevista. Solo abrir rewind/lag compensation si el beneficio justifica usar el historial ya existente.

**Cierre:** decisión documentada; no mezclar rewind con una nueva arma.

---

## 15. Fase 11 — Retirar el prototipo de proyectiles heredado

No habrá armas de proyectiles en el juego final. Esta fase es una limpieza posterior al catálogo hitscan estable; no debe ejecutarse en masa ni mientras existan consumidores dudosos del template.

### F11.1 — Auditar dependencias del prototipo de proyectiles

**Tipo:** diagnóstico.

**Dependencia:** F10 estable.

**Alcance:** identificar ramas de disparo, componentes ECS, ghosts, prefabs, VFX, sonidos y campos de `WeaponData` usados exclusivamente por proyectiles, daño directo y AoE heredados.

**Cierre:** manifiesto `conservar/retirar/dudoso` sin borrar archivos.

### F11.2 — Retirar la ruta de gameplay de proyectiles

**Tipo:** limpieza funcional.

**Dependencia:** F11.1.

**Alcance:** eliminar en un bloque controlado la selección `WeaponType.Projectile` y sus consumidores de disparo, conservando temporalmente assets o serialización si todavía evitan referencias rotas.

**Cierre:** las cinco armas hitscan, daño, kills, respawn y Direct 2P permanecen funcionales; ningún arma puede crear un proyectil.

### F11.3 — Retirar ghosts, scripts y assets exclusivos aprobados

**Tipo:** limpieza reversible por lotes.

**Dependencias:** F11.1, F11.2 y aprobación del manifiesto.

**Alcance:** retirar primero prefabs/ghosts, después scripts y finalmente arte/audio que no tenga otros consumidores. Un lote por vez.

**Cierre:** baking y compilación sin referencias faltantes; escenas y prefabs limpios; reducción registrada.

---

## 16. Fase 12 — Capacidad, limpieza y cosmética

### F12.1 — Validación obligatoria de cuatro jugadores

**Tipo:** integración.

**Dependencia:** arsenal, pickups, score y rematch estables.

**Alcance:** `V6` durante varias partidas; joins/leaves, muertes simultáneas, pickups disputados y rematch.

**Cierre:** 4P se declara soportado o se abren defectos pequeños específicos antes de continuar.

### F12.2 — Prueba de techo con ocho jugadores

**Tipo:** diagnóstico/capacidad.

**Dependencia:** F12.1.

**Alcance:** `V7`; medir estabilidad, CPU, colas, ancho de banda, spawn congestionado y legibilidad de scoreboard.

**Cierre:** 8P se declara soportado, condicionado o fuera de alcance. Nunca se sube el máximo por encima de 8.

### F12.3 — Retirar código y paquetes de Relay

**Tipo:** limpieza.

**Dependencias:** F4.6 y validación final de conexión directa.

**Alcance:** primero consumidores C#/UI; luego configuración/servicios; finalmente paquetes exclusivos si no tienen dependencias compartidas. Un sub-bloque por capa.

**Cierre:** `V0`, `V1`, `V6` y builds previstos siguen funcionando sin símbolos/referencias de Relay.

### F12.4 — Limpiar inputs heredados

**Tipo:** limpieza.

**Dependencia:** movimiento y arsenal estables.

**Alcance:** revisar uno por uno `Interact`, `Crouch`, `Previous`, `Next`, reload y duplicados. Eliminar solo acciones sin consumidores.

**Cierre:** input asset regenerado/compilado y controles objetivos completos.

### F12.5 — Auditar arte de entorno

**Tipo:** diagnóstico.

**Alcance:** lista de modelos, texturas y materiales sin uso tras eliminar la escena original; comprobar GUIDs, Addressables, cargas por código y subassets.

**Cierre:** manifiesto “conservar/eliminar/dudoso”. No borrar en este bloque.

### F12.6 — Retirar arte aprobado

**Tipo:** limpieza reversible.

**Dependencia:** F12.5 y aprobación del lote.

**Alcance:** lotes pequeños por carpeta o conjunto de dependencias, con Unity abierto después de cada lote.

**Cierre:** escenas/prefabs sin referencias faltantes y reducción registrada.

### F12.7 — Auditar audio escuchándolo

**Tipo:** diagnóstico manual.

**Alcance:** referencias más escucha y clasificación por uso objetivo; separar música/ambiente, armas, jugador y template original.

**Cierre:** manifiesto “conservar/eliminar/dudoso”. No borrar por el único criterio de GUID.

### F12.8 — Retirar audio aprobado

**Tipo:** limpieza reversible.

**Dependencia:** F12.7 y aprobación del lote.

**Cierre:** banco/SoundDefs sin referencias rotas; disparos, pasos, daño y UI verificados manualmente.

### F12.9 — Retirar tutorial y UI alternativa obsoleta

**Tipo:** limpieza.

**Dependencia:** UI final estable.

**Alcance:** un grupo pequeño por vez, comprobando que `UI.prefab` no lo referencia.

**Cierre:** `V0`, menú, HUD, respawn y end screen.

### F12.10 — Cosmética sin gameplay

**Tipo:** fase futura.

**Dependencia:** jugador único y 4P estable.

**Alcance inicial:** elegir color o `CosmeticId` permitido, replicarlo y aplicarlo solo a presentación.

**Cierre:** dos jugadores con cosméticas distintas conservan exactamente collider, movimiento, vida y arsenal iguales.

---

## 17. Hitos de entrega

### Hito A — Base estable

F0 + F1 completadas. Caída larga y pasos funcionan; se conserva o descarta `CharacterController` con evidencia.

### Hito B — Identidad de juego

F2 + F3 + F4 completadas. Jugador único, dash con `Shift`, jump pads direccionales y conexión directa configurable.

### Hito C — Partida FFA cerrada

F5 + F6 completadas. Puntos/kills/accidentes, empate, scoreboard, salida y rematch.

### Hito D — Loop de arena

F7 + F8 + F9 completadas. Pistola inicial, arsenal por slots, pickups, drops y salud.

### Hito E — Contenido y cierre técnico

F10 + F11 + las partes necesarias de F12. Catálogo hitscan definitivo, retiro del prototipo de proyectiles, capacidad 4/8, limpieza y cosmética opcional.

## 18. Primer bloque recomendado

Comenzar por **F0.1** y luego **F1.1**. No conviene tocar dash, pickups o score antes de capturar el fallo de caída actual: una corrección basada solo en síntomas puede ocultar la transición incorrecta de suelo y dejar el bug latente para jump pads, respawn o reconciliación.

Después de F1.8, el primer bloque estructural recomendado es **F2.1**, no el arsenal. Tener un único jugador de gameplay reduce a la mitad el riesgo de corregir un prefab y olvidar el otro.
