// In-browser OCR for receipt photos using Tesseract.js. The image never leaves the device;
// only the OCR engine and English language data are downloaded from the jsDelivr CDN (then cached by the browser).
const TESSERACT_URL = 'https://cdn.jsdelivr.net/npm/tesseract.js@7.0.0/dist/tesseract.min.js';
const TESSERACT_SRI = 'sha384-2BQ3U3OdKOb0Uczxqr41I9UvZkzr4V9Hv8uSzMMZAlmhsFClvdZX5wi5fDCzG+tM';
const MAX_DIMENSION = 2400;
const MIN_DIMENSION = 1200;

let tesseractLoader;
let previewUrl;

function loadTesseract() {
    if (window.Tesseract) {
        return Promise.resolve(window.Tesseract);
    }

    tesseractLoader ??= new Promise((resolve, reject) => {
        const script = document.createElement('script');
        script.src = TESSERACT_URL;
        script.integrity = TESSERACT_SRI;
        script.crossOrigin = 'anonymous';
        script.async = true;
        script.onload = () => resolve(window.Tesseract);
        script.onerror = () => {
            tesseractLoader = undefined;
            script.remove();
            reject(new Error('Could not download the text recognition engine. Check your internet connection and try again.'));
        };
        document.head.appendChild(script);
    });

    return tesseractLoader;
}

function selectedFile(input) {
    const file = input?.files?.[0];
    if (!file) {
        throw new Error('No image selected.');
    }
    return file;
}

export function createPreview(input) {
    const file = input?.files?.[0];
    if (!file) {
        return null;
    }
    if (previewUrl) {
        URL.revokeObjectURL(previewUrl);
    }
    previewUrl = URL.createObjectURL(file);
    return previewUrl;
}

// Scale to a size Tesseract handles well, convert to greyscale and stretch the contrast,
// which noticeably improves accuracy on faded thermal-paper receipts.
async function prepareImage(file) {
    const bitmap = await createImageBitmap(file);
    const longest = Math.max(bitmap.width, bitmap.height);
    const scale = longest > MAX_DIMENSION ? MAX_DIMENSION / longest
        : longest < MIN_DIMENSION ? MIN_DIMENSION / longest
            : 1;
    const width = Math.round(bitmap.width * scale);
    const height = Math.round(bitmap.height * scale);

    const canvas = document.createElement('canvas');
    canvas.width = width;
    canvas.height = height;
    const ctx = canvas.getContext('2d', { willReadFrequently: true });
    ctx.drawImage(bitmap, 0, 0, width, height);
    bitmap.close();

    const image = ctx.getImageData(0, 0, width, height);
    const px = image.data;
    const histogram = new Uint32Array(256);
    for (let i = 0; i < px.length; i += 4) {
        const grey = Math.round(0.299 * px[i] + 0.587 * px[i + 1] + 0.114 * px[i + 2]);
        px[i] = grey;
        histogram[grey]++;
    }

    // Use the 2nd and 98th percentiles so a few very dark/bright pixels don't defeat the stretch.
    const pixelCount = px.length / 4;
    let low = 0, high = 255, seen = 0;
    for (let v = 0; v < 256; v++) {
        seen += histogram[v];
        if (seen >= pixelCount * 0.02) { low = v; break; }
    }
    seen = 0;
    for (let v = 255; v >= 0; v--) {
        seen += histogram[v];
        if (seen >= pixelCount * 0.02) { high = v; break; }
    }
    const range = Math.max(1, high - low);

    for (let i = 0; i < px.length; i += 4) {
        const stretched = Math.min(255, Math.max(0, ((px[i] - low) * 255) / range));
        px[i] = px[i + 1] = px[i + 2] = stretched;
    }
    ctx.putImageData(image, 0, 0);
    return canvas;
}

export async function recognize(input, progressRef) {
    const file = selectedFile(input);
    let lastStatus = '';
    let lastProgress = -1;
    const report = (status, progress) => {
        // Throttle callbacks into .NET; Tesseract logs very frequently.
        if (status !== lastStatus || progress - lastProgress >= 0.02 || progress === 1) {
            lastStatus = status;
            lastProgress = progress;
            progressRef.invokeMethodAsync('ReportProgress', status, progress).catch(() => { });
        }
    };

    report('loading text recognition engine', 0);
    const Tesseract = await loadTesseract();
    report('preparing image', 0);
    const canvas = await prepareImage(file);

    const worker = await Tesseract.createWorker('eng', Tesseract.OEM.LSTM_ONLY, {
        logger: m => report(m.status, m.progress ?? 0),
    });
    try {
        await worker.setParameters({
            // Treat the receipt as one uniform block so item names stay on the same line as their prices.
            tessedit_pageseg_mode: Tesseract.PSM.SINGLE_BLOCK,
            preserve_interword_spaces: '1',
            user_defined_dpi: '300',
        });
        const { data } = await worker.recognize(canvas);
        return data.text ?? '';
    } finally {
        await worker.terminate();
    }
}

export function copyText(text) {
    return navigator.clipboard.writeText(text);
}
