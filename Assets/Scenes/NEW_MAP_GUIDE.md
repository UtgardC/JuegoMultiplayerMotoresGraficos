# Guía para construir el nuevo mapa

La escena jugable debe seguir llamándose `GameScene` y permanecer en `Assets/Scenes/GameScene.unity`.

## Jerarquía que no se debe borrar

- `GameResourcesSubScene`: registra los prefabs ECS/NetCode.
- `Battlefield`: pese al nombre, carga `SpawnPointsSubScene`; no es el mapa viejo.
- `GhostSpawnerManager`: crea los managers de jugadores y efectos.
- `LeaderboardSpawner`: crea el leaderboard usado por el servidor.

El mapa editable nuevo vive bajo `NEW_MAP_ROOT`. La carpeta `Geometry_REPLACE_ME` contiene una arena gris provisional que puede reemplazarse pieza por pieza.

## Geometría

1. Construir primero un graybox con cubos y probar escala/recorridos antes de importar arte final.
2. Todo suelo, pared, rampa o plataforma sólida debe tener un collider.
3. Asignar la layer `Ground` a superficies caminables y obstáculos del escenario. El controlador usa esa layer para detectar suelo.
4. Evitar colliders finos, caras abiertas y huecos por los que pueda caer el `CharacterController`.
5. Mantener una barrera perimetral o un volumen de muerte; la arena provisional usa cuatro paredes.
6. Separar decoración sin collider de la geometría de colisión cuando el modelo final sea complejo.

## Spawnpoints

Los cinco spawnpoints funcionales están en `SpawnPointsSubScene`, no dentro de los pads visuales.

- Mantenerlos dentro de esa SubScene y conservar el componente `SpawnPointAuthoring`.
- Separarlos al menos 4 metros entre sí.
- Colocarlos unos 0,2 metros por encima del suelo o de su plataforma.
- No encerrarlos dentro de paredes, props o colliders.
- Su rotación determina hacia dónde aparece mirando el jugador.
- Los objetos `SpawnPad_01` a `SpawnPad_05` son únicamente visuales: mover siempre el spawnpoint funcional correspondiente si se mueve un pad.

## Diseño recomendado para dos jugadores

- Crear al menos dos rutas entre zonas, para que una sola puerta no se convierta en cuello de botella.
- Intercalar coberturas de 1 a 2 metros de alto cada 8-12 metros de espacio abierto.
- Evitar líneas de tiro directas entre spawnpoints.
- Para probar sprint, incluir un tramo recto de 15-20 metros y una ruta con giros/obstáculos.
- Empezar con una sola altura. Añadir plataformas, rampas o jump pads solo después de validar respawns y colisiones.

## Iluminación y rendimiento

- Mantener una `Directional Light` durante graybox.
- No hornear iluminación ni Probe Volumes hasta que la geometría sea estable.
- Marcar como estática solo la geometría que nunca se moverá.
- Reutilizar materiales y evitar texturas 4K durante la etapa de diseño.

## Validación antes de arte final

1. Host y segundo cliente conectan correctamente.
2. Ambos aparecen en puntos distintos y mirando hacia la arena.
3. Muerte y respawn funcionan varias veces.
4. No hay lugares donde atravesar el suelo o quedar atrapado.
5. Rifle, shotgun, proyectiles y decals colisionan con el escenario.
6. El dash con `Shift` funciona en direcciones cardinales y diagonales sin desincronización ni activaciones repetidas.
7. El leaderboard aparece y actualiza puntuaciones.
