// An analog dial's hands (Dial.razor): dragging around the scale, the keys and the wheel, each told to the page as it
// happens.  The scale runs 300 degrees clockwise from about 7 o'clock; past either end the dial stays at that end, and a
// drag can't jump from one end to the other across the gap at the bottom.  A press in the middle that doesn't move is a
// click: type the number.

const keys = new Set(['ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'PageUp', 'PageDown', 'Home', 'End']);

export function attach(svg, dial) {
    let dragging = false;
    let moved = false;
    let start = null;
    let last = null;          // the last fraction sent, so the gap at the bottom can't be crossed
    let frame = 0;
    let wheelAt = -Infinity;

    const centre = () => {
        const box = svg.getBoundingClientRect();
        return { x: box.left + (box.width * 110) / 220, y: box.top + (box.height * 110) / 236, scale: box.width / 220 };
    };

    const fractionAt = (event) => {
        const c = centre();
        const angle = (Math.atan2(event.clientX - c.x, c.y - event.clientY) * 180) / Math.PI;   // clockwise from 12
        let fraction = Math.min(1, Math.max(0, (angle + 150) / 300));
        if (last !== null && Math.abs(fraction - last) > 0.5) {
            fraction = last > 0.5 ? 1 : 0;   // across the gap: stay at the end it came from
        }

        return fraction;
    };

    const send = (fraction) => {
        last = fraction;
        cancelAnimationFrame(frame);
        frame = requestAnimationFrame(() => dial.invokeMethodAsync('Turn', fraction));
    };

    const down = (event) => {
        if (svg.getAttribute('aria-disabled') === 'true' || event.button > 0) {
            return;
        }

        dragging = true;
        moved = false;
        start = { x: event.clientX, y: event.clientY };
        last = null;
        svg.setPointerCapture(event.pointerId);
        svg.focus({ focusVisible: false });   // the keys work after a press, with no focus ring: the hand is on it
        event.preventDefault();
    };

    const move = (event) => {
        if (!dragging) {
            return;
        }

        if (!moved && Math.hypot(event.clientX - start.x, event.clientY - start.y) > 4) {
            moved = true;
        }

        if (moved) {
            send(fractionAt(event));
        }
    };

    const up = (event) => {
        if (!dragging) {
            return;
        }

        dragging = false;
        svg.releasePointerCapture(event.pointerId);
        if (moved) {
            send(fractionAt(event));
            return;
        }

        const c = centre();
        if (Math.hypot(event.clientX - c.x, event.clientY - c.y) < 40 * c.scale) {
            dial.invokeMethodAsync('Edit');
        } else {
            send(fractionAt(event));   // a click on the scale turns straight to it
        }
    };

    const key = (event) => {
        if (keys.has(event.key)) {
            event.preventDefault();
            dial.invokeMethodAsync('Key', event.key);
        } else if (event.key === 'Enter' || event.key === ' ') {
            event.preventDefault();
            dial.invokeMethodAsync('Edit');
        }
    };

    const wheel = (event) => {
        if (svg.getAttribute('aria-disabled') === 'true') {
            return;                // the page scrolls under a dial that can't be turned
        }

        event.preventDefault();
        const now = performance.now();
        if (now - wheelAt < 60) {
            return;
        }

        wheelAt = now;
        dial.invokeMethodAsync('Key', event.deltaY < 0 ? 'ArrowUp' : 'ArrowDown');
    };

    svg.addEventListener('pointerdown', down);
    svg.addEventListener('pointermove', move);
    svg.addEventListener('pointerup', up);
    svg.addEventListener('pointercancel', up);
    svg.addEventListener('keydown', key);
    svg.addEventListener('wheel', wheel, { passive: false });

    return {
        dispose() {
            cancelAnimationFrame(frame);
            svg.removeEventListener('pointerdown', down);
            svg.removeEventListener('pointermove', move);
            svg.removeEventListener('pointerup', up);
            svg.removeEventListener('pointercancel', up);
            svg.removeEventListener('keydown', key);
            svg.removeEventListener('wheel', wheel);
        },
    };
}
