/** Grand côté d'une image envoyée : assez pour lire un cachet, assez léger pour un réseau lent. */
const LONGEST_SIDE = 1600;
const QUALITY = 0.86;

/**
 * Prépare une image choisie sur l'appareil : réduite et réécrite en JPEG dans la page. Une photo de téléphone de 6 Mo part ainsi en
 * quelques centaines de kilo-octets, sans sa position GPS. Null si le fichier n'est pas une image que le navigateur sait lire.
 */
export async function preparePicture(file: Blob): Promise<Blob | null> {
  let image: ImageBitmap;
  try {
    image = await createImageBitmap(file, { imageOrientation: 'from-image' });
  } catch {
    return null;
  }
  const scale = Math.min(1, LONGEST_SIDE / Math.max(image.width, image.height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(image.width * scale);
  canvas.height = Math.round(image.height * scale);
  const context = canvas.getContext('2d')!;
  // Un PNG transparent deviendrait noir.
  context.fillStyle = '#fff';
  context.fillRect(0, 0, canvas.width, canvas.height);
  context.drawImage(image, 0, 0, canvas.width, canvas.height);
  image.close();
  return new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', QUALITY));
}
