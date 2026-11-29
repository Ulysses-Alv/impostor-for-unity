# Roadmap de ImpostorSystem para Unity

El objetivo es convertir el prototipo en un asset gratuito y modificable para Unity. El flujo final: seleccionás un objeto, configurás la captura, comparás el impostor con el original y guardás un prefab reutilizable. No tenés que agregar un script ni rearmar la jerarquía del modelo.

La base inicial de validación es **Unity 6.3, URP 17.3 y Windows (Direct3D 11)**. **URP Forward** es el camino principal. Forward+ entra en la 1.0 con el nivel de soporte que se pueda documentar. HDRP, Built-in y los modos Deferred quedan fuera del alcance.

## 0.1 — Bake confiable en el proyecto actual

- Mantener el inspector y el componente `Impostor` como puente temporal. No hacer una ventana nueva, pulir la UI ni empaquetar por UPM en este hito.
- Corregir el recorte de captura y agregar un caso de regresión con un modelo alto y pivote bajo. Verificar el encuadre tanto en hemisferio como en esfera completa.
- Generar un prefab reutilizable que conserve sus referencias al mesh, al material y a los atlas. Si el bake se cancela o falla, no debe dejar archivos parciales ni modificar el original.

**Criterio de salida:** el modelo de prueba se hornea sin el recorte conocido, el prefab sigue funcionando al reabrir el proyecto y se ve correctamente en una build de Windows con URP Forward.

## 0.2 — Ventana de bake, cámaras visibles y preview 3D

- Crear una `EditorWindow` con UI Toolkit: UXML para la estructura y USS para los estilos. Desde la selección actual, mostrar qué renderers se van a capturar, qué ajustes están activos y dónde se va a guardar la salida.
- Validar la selección antes de hornear. Si un renderer o material no es compatible, identificarlo y explicar cómo corregirlo. Mostrar cuántas vistas entran y cuántos texels útiles tiene cada una.
- Separar la ventana, la configuración y la lógica de bake. La ventana usa el mismo baker que la 0.1; no duplica la captura ni el guardado.
- **Scene View:** mostrar dónde se ubican las cámaras virtuales. Resaltar la vista elegida y mostrar su dirección y encuadre, sin crear cámaras en la escena ni hornear al cambiar los ajustes.
- **Preview 3D:** generar a pedido un impostor temporal a 512 px con la misma geometría de captura. Orbitar y hacer zoom dentro de la ventana, con iluminación aislada y sin guardar assets.

**Criterio de salida:** se puede inspeccionar la captura en la escena, girar el resultado temporal y hornear desde la ventana sin agregar `Impostor`, crear un objeto padre auxiliar ni alterar el modelo original.

## 0.3 — Comparación en Scene View y Prefab Mode

- **Prefab Mode:** extender la inspección de captura y la previsualización de la 0.2 a la edición aislada de prefabs.
- **Comparación A/B:** alternar entre el original y el impostor en el mismo lugar, sin mover la cámara ni cambiar la iluminación. Comparar a la distancia de uso del LOD para detectar recortes, pérdida de silueta, saltos entre vistas y diferencias de oclusión o sombras.
- **Resolución en pantalla:** mostrar cuánto ocupa el objeto en píxeles y cuántos texels útiles tiene cada vista según el atlas configurado, sin confundirlo con la resolución del preview temporal. Así se puede decidir si conviene aumentar el atlas, reducir la cantidad de vistas o usar el impostor desde más lejos.

**Criterio de salida:** tanto en una escena como al editar un prefab, se pueden inspeccionar la captura, comparar el original y el impostor sin mover la cámara y ver la relación entre píxeles en pantalla y texels por vista. El preview no crea assets persistentes ni ensucia la escena o el prefab.

## 1.0 — Asset gratuito listo para publicar

- Pulir el flujo completo: estados vacíos, errores claros, progreso, cancelación y acceso al resultado. El primer bake tiene que poder hacerse siguiendo una guía corta.
- Empaquetar por UPM. Incluir una escena de ejemplo, instrucciones de instalación, límites conocidos y una guía breve para extender la UI, la captura o el shader. Confirmar la licencia del código original y los avisos y permisos de redistribución antes de publicar.
- **Forward:** validar instalación, bake, preview y renderizado del prefab en un proyecto limpio, incluido el Player de Windows.
- **Medición de referencia:** comparar el mesh y el impostor en el Player con el mismo recorrido de cámara y ajustes de render. Registrar calidad visual y tiempo de GPU en milisegundos, junto con la escena y el hardware usados. No fijar una mejora universal como requisito de publicación.
- **Forward+:** incluir la ruta de compatibilidad para el bake y el renderizado. La paridad con Forward y una validación completa no bloquean la publicación. Si el soporte queda limitado, documentar qué funciona y qué no; si no se probó, marcarlo explícitamente como **experimental, no validado**.

**Criterio de salida:** otra persona puede instalar el paquete, hornear un modelo de ejemplo y usar el prefab generado en un proyecto URP Forward limpio. La documentación distingue lo validado de lo experimental.

## Exploración después de la 1.0 — sin compromiso de soporte

- **XR:** si entra en alcance, probar primero el atlas horneado actual con reproyección por ojo. Validar la disparidad y el paralaje en un visor, a la distancia donde se usaría el impostor, sin introducir recaptura en runtime.
- **Ray marching de profundidad:** ensayarlo como variante optativa solo si queda un artefacto reproducible a la distancia de uso. Conservar el shader actual como referencia y adoptar la variante solo si la mejora visual justifica el costo de GPU medido.
