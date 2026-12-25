/**
 * The answer of a generated upload: the address the server put the file at, and the picture's size.
 * `width` and `height` are null for a file that is no raster picture.
 */
export interface UploadedFile {
  url: string;
  width: number | null;
  height: number | null;
}

/**
 * The form data of a generated upload: the file, and `name` when the form has a display name.
 * The server makes the file's address from the bytes and `name`; it never reads the file's own name.
 */
export function buildUploadFormData(file: File, name?: string | null): FormData {
  const formData = new FormData();
  formData.append('file', file);
  if (name != null && name.trim() !== '') formData.append('name', name);
  return formData;
}
