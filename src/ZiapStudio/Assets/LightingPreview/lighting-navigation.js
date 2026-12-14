/* Presentation navigation only. The original MZ camera and game resolution stay intact. */
(() => {
    "use strict";
    window.ZiapLightingNavigation = { create({ canvas, viewport, state, ready, render }) {
        state.pan = { x: 0, y: 0 };
        const $ = id => document.getElementById(id), svg = $("map-navigator"), ns = "http://www.w3.org/2000/svg";
        const clamp = (value, min, max) => Math.max(min, Math.min(max, value));
        const mod = (value, size) => ((value % size) + size) % size;
        const map = () => ({ width: $gameMap.width() * $gameMap.tileWidth(), height: $gameMap.height() * $gameMap.tileHeight(),
            loopX: $gameMap.isLoopHorizontal(), loopY: $gameMap.isLoopVertical() });
        function scale() {
            if (!state.app) return 1;
            const bounds = ready() ? map() : { width: Graphics.width, height: Graphics.height };
            return state.fit ? Math.min(4, viewport.clientWidth / Math.min(bounds.width, Graphics.width), viewport.clientHeight / Math.min(bounds.height, Graphics.height)) : state.zoom;
        }
        function constrainPan(value, pixels, logical, origin, size, loop, zoom) {
            const overflow = Math.max(0, (logical - pixels / zoom) / 2);
            if (loop) return clamp(value, -overflow, overflow);
            const base = (pixels / zoom - logical) / 2;
            // A small map is centered; a larger map must cover the visible part of the frame.
            if (size <= Math.min(logical, pixels / zoom)) return clamp(origin + logical / 2 - size / 2, -overflow, overflow);
            const min = Math.max(-overflow, pixels / zoom - base + origin - size);
            const max = Math.min(overflow, origin - base);
            return min <= max ? clamp(value, min, max) : clamp(value, -overflow, overflow);
        }
        function resize() {
            if (!state.app) return;
            const zoom = scale();
            if (ready()) {
                const bounds = map();
                state.pan.x = constrainPan(state.pan.x, viewport.clientWidth, Graphics.width, $gameMap.displayX() * $gameMap.tileWidth(), bounds.width, bounds.loopX, zoom);
                state.pan.y = constrainPan(state.pan.y, viewport.clientHeight, Graphics.height, $gameMap.displayY() * $gameMap.tileHeight(), bounds.height, bounds.loopY, zoom);
            }
            canvas.style.width = `${Graphics.width * zoom}px`; canvas.style.height = `${Graphics.height * zoom}px`;
            canvas.style.left = `${(viewport.clientWidth - Graphics.width * zoom) / 2 + state.pan.x * zoom}px`;
            canvas.style.top = `${(viewport.clientHeight - Graphics.height * zoom) / 2 + state.pan.y * zoom}px`;
            $("zoom").textContent = `${Math.round(zoom * 100)}%`;
            update();
        }
        function center() {
            return { x: $gameMap.displayX() * $gameMap.tileWidth() + Graphics.width / 2 - state.pan.x,
                y: $gameMap.displayY() * $gameMap.tileHeight() + Graphics.height / 2 - state.pan.y };
        }
        function moveTo(x, y) {
            if (!ready() || !Number.isFinite(x) || !Number.isFinite(y)) return;
            const bounds = map(), zoom = scale();
            const limit = (value, size, span, loop) => loop ? value : size <= span ? size / 2 : clamp(value, span / 2, size - span / 2);
            x = limit(x, bounds.width, Math.min(Graphics.width, viewport.clientWidth / zoom), bounds.loopX);
            y = limit(y, bounds.height, Math.min(Graphics.height, viewport.clientHeight / zoom), bounds.loopY);
            $gameMap.setDisplayPos((x - Graphics.width / 2) / $gameMap.tileWidth(), (y - Graphics.height / 2) / $gameMap.tileHeight());
            state.pan.x = bounds.loopX ? 0 : $gameMap.displayX() * $gameMap.tileWidth() + Graphics.width / 2 - x;
            state.pan.y = bounds.loopY ? 0 : $gameMap.displayY() * $gameMap.tileHeight() + Graphics.height / 2 - y;
            resize(); render();
        }
        function panBy(dx, dy) {
            if (!ready()) return;
            const point = center(), zoom = scale(); moveTo(point.x - dx / zoom, point.y - dy / zoom);
        }
        function zoomTo(value, anchor = null) {
            if (!state.app) return;
            if (value === "fit") { state.fit = true; state.pan = { x: 0, y: 0 }; resize(); return; }
            if (!Number.isFinite(value) || value <= 0) return;
            const oldScale = scale(), point = ready() ? center() : null;
            const dx = anchor ? anchor.x - viewport.clientWidth / 2 : 0, dy = anchor ? anchor.y - viewport.clientHeight / 2 : 0;
            state.fit = false; state.zoom = clamp(value, .04, 24);
            resize();
            if (point) moveTo(point.x + dx / oldScale - dx / state.zoom, point.y + dy / oldScale - dy / state.zoom);
        }
        function visible() {
            const zoom = scale(), left = (viewport.clientWidth - Graphics.width * zoom) / 2 + state.pan.x * zoom,
                top = (viewport.clientHeight - Graphics.height * zoom) / 2 + state.pan.y * zoom;
            const x = Math.max(0, -left) / zoom, y = Math.max(0, -top) / zoom;
            return { x: $gameMap.displayX() * $gameMap.tileWidth() + x, y: $gameMap.displayY() * $gameMap.tileHeight() + y,
                width: Math.max(0, Math.min(Graphics.width * zoom + left, viewport.clientWidth) - Math.max(0, left)) / zoom,
                height: Math.max(0, Math.min(Graphics.height * zoom + top, viewport.clientHeight) - Math.max(0, top)) / zoom };
        }
        function append(name, attributes) { const node = document.createElementNS(ns, name); for (const [key, value] of Object.entries(attributes)) node.setAttribute(key, value); svg.append(node); }
        function update() {
            $("map-overview").hidden = !ready(); if (!ready()) return;
            const bounds = map(), area = visible(), tw = $gameMap.tileWidth(), th = $gameMap.tileHeight();
            $("map-size").textContent = `${$gameMap.width()} × ${$gameMap.height()} tile${bounds.loopX || bounds.loopY ? " · ciclica " + (bounds.loopX ? "↔" : "") + (bounds.loopY ? "↕" : "") : ""}`;
            $("map-visible").textContent = `Vista: ${Math.ceil(Math.min(area.width, bounds.width) / tw)} × ${Math.ceil(Math.min(area.height, bounds.height) / th)} tile`;
            svg.setAttribute("viewBox", `0 0 ${bounds.width} ${bounds.height}`); svg.replaceChildren();
            append("rect", { x: 0, y: 0, width: bounds.width, height: bounds.height, class: "map-outline" });
            for (const event of $gameMap.events()) {
                if(state.tileEvents?.includes(event))continue;
                if (!["light", "fire", "flashlight"].includes(event.getLightType())) continue;
                append("circle", { cx: mod((event._realX + .5) * tw, bounds.width), cy: mod((event._realY + .5) * th, bounds.height), r: Math.max(bounds.width, bounds.height) / 90, class: "map-light" });
            }
            const segments = (start, length, size, loop) => {
                if (length >= size) return [[0, size]];
                if (!loop) { const first = clamp(start, 0, size); return [[first, Math.max(0, Math.min(start + length, size) - first)]]; }
                start = mod(start, size); return start + length <= size ? [[start, length]] : [[start, size - start], [0, start + length - size]];
            };
            for (const [x, width] of segments(area.x, area.width, bounds.width, bounds.loopX))
                for (const [y, height] of segments(area.y, area.height, bounds.height, bounds.loopY))
                    append("rect", { x, y, width, height, class: "map-visible-area" });
        }
        viewport.addEventListener("wheel", event => {
            if (!ready()) return; event.preventDefault();
            const unit = event.deltaMode === 1 ? 16 : event.deltaMode === 2 ? viewport.clientHeight : 1;
            const dx = event.deltaX * unit, dy = event.deltaY * unit;
            if (!event.ctrlKey && event.shiftKey) panBy(-(dy || dx), 0);
            else if (!event.ctrlKey && event.altKey) panBy(-dx, -dy);
            else if (!event.ctrlKey && dx !== 0) panBy(-dx, -dy);
            else if (dy !== 0) {
                const rect = viewport.getBoundingClientRect();
                zoomTo(scale() * Math.exp(-clamp(dy, -400, 400) * .002), { x: event.clientX - rect.left, y: event.clientY - rect.top });
            }
        }, { passive: false });
        let navigating = null;
        function navigate(event) {
            if (!ready()) return;
            const point = svg.createSVGPoint(); point.x = event.clientX; point.y = event.clientY;
            const matrix = svg.getScreenCTM(); if (!matrix) return;
            const location = point.matrixTransform(matrix.inverse()); moveTo(location.x, location.y);
        }
        svg.addEventListener("pointerdown", event => {
            if (event.button !== 0 || !ready()) return; event.preventDefault(); event.stopPropagation();
            navigating = event.pointerId; svg.setPointerCapture(event.pointerId); navigate(event);
        });
        svg.addEventListener("pointermove", event => { if (navigating === event.pointerId) navigate(event); });
        function stop(event) { if (navigating !== event.pointerId) return; navigating = null; if (svg.hasPointerCapture(event.pointerId)) svg.releasePointerCapture(event.pointerId); }
        svg.addEventListener("pointerup", stop); svg.addEventListener("pointercancel", stop); svg.addEventListener("lostpointercapture", stop);
        svg.addEventListener("keydown", event => {
            if (!ready()) return; const point = center(), step = event.shiftKey ? 10 : 1;
            const delta = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[event.key];
            if (delta) { event.preventDefault(); moveTo(point.x + delta[0] * $gameMap.tileWidth() * step, point.y + delta[1] * $gameMap.tileHeight() * step); }
            else if (event.key === "Home") { event.preventDefault(); centerMap(); }
        });
        function centerMap() { if (ready()) { const bounds = map(); moveTo(bounds.width / 2, bounds.height / 2); } }
        $("center-map").onclick = centerMap;
        return { resize, scale, center, moveTo, panBy, zoom: zoomTo, visible, update, centerMap,
            camera() { return { x: $gameMap.displayX(), y: $gameMap.displayY(), pan: { ...state.pan } }; },
            restore(pan) { state.pan = { x: Number.isFinite(pan?.x) ? pan.x : 0, y: Number.isFinite(pan?.y) ? pan.y : 0 }; resize(); },
            pointer(event) { const rect = canvas.getBoundingClientRect(); return { x: (event.clientX - rect.left) * Graphics.width / rect.width, y: (event.clientY - rect.top) * Graphics.height / rect.height }; } };
    } };
})();
