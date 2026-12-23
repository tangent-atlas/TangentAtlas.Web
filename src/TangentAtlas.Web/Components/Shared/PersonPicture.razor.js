// Crops a picture in the browser: it fills the square, is moved by dragging or the arrow keys, and is zoomed by the slider.
// What is read back is the square alone, 256 pixels a side, drawn anew: nothing else that was in the file goes with it.
const side = 256;
const largestFile = 10 * 1024 * 1024;

export function attach(canvas, zoom, file, component) {
    const context = canvas.getContext('2d');
    let picture = null;
    let x = 0;   // the picture's centre, from the square's
    let y = 0;

    const draw = () => {
        if (!picture) {
            return;
        }

        const scale = Math.max(side / picture.width, side / picture.height) * Number(zoom.value);
        const width = picture.width * scale;
        const height = picture.height * scale;
        const across = (width - side) / 2;
        const down = (height - side) / 2;
        x = Math.max(-across, Math.min(across, x));   // it always covers the square
        y = Math.max(-down, Math.min(down, y));
        context.fillStyle = '#fff';
        context.fillRect(0, 0, side, side);
        context.imageSmoothingQuality = 'high';
        context.drawImage(picture, x - across, y - down, width, height);
    };
    const move = (right, down) => {
        x += right;
        y += down;
        draw();
    };

    file.addEventListener('change', async () => {
        const chosen = file.files[0];
        file.value = '';   // choosing the same file again is a change too
        if (!chosen) {
            return;
        }

        if (chosen.size > largestFile) {
            await component.invokeMethodAsync('Refused', 'That picture is over 10 MB.');
            return;
        }

        try {
            const opened = await createImageBitmap(chosen);
            picture?.close();
            picture = opened;
        } catch {
            await component.invokeMethodAsync('Refused', 'Your browser can\'t open that file as a picture.');
            return;
        }

        x = 0;
        y = 0;
        zoom.value = '1';
        draw();
        await component.invokeMethodAsync('Chosen');
    });
    zoom.addEventListener('input', draw);

    canvas.addEventListener('pointerdown', (event) => canvas.setPointerCapture(event.pointerId));
    canvas.addEventListener('pointermove', (event) => {
        if (canvas.hasPointerCapture(event.pointerId)) {
            const shown = side / canvas.getBoundingClientRect().width;
            move(event.movementX * shown, event.movementY * shown);
        }
    });
    canvas.addEventListener('keydown', (event) => {
        const step = { ArrowLeft: [-8, 0], ArrowRight: [8, 0], ArrowUp: [0, -8], ArrowDown: [0, 8] }[event.key];
        if (step) {
            event.preventDefault();
            move(...step);
        }
    });

    return {
        read: () => new Promise((resolve, reject) => canvas.toBlob((blob) => blob ? resolve(blob) : reject(new Error('The picture could not be read.')), 'image/png')),
    };
}
