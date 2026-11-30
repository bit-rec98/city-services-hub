import axios from 'axios';

/**
 * Mensaje para mostrar de un error de la API. Los servicios responden `{ message }` (turnos) o
 * `{ errors: { campo: [mensajes] } }` (validación). Nunca se muestra el detalle técnico.
 */
export const getErrorMessage = (error: unknown, fallback = 'Ocurrió un error. Intentá de nuevo.'): string => {
  if (axios.isAxiosError(error)) {
    if (!error.response) return 'No pudimos conectarnos con el servidor. Revisá tu conexión.';

    const data = error.response.data as { message?: string; errors?: Record<string, string[]> } | undefined;
    if (data?.message) return data.message;
    const first = data?.errors && Object.values(data.errors).flat()[0];
    if (first) return first;

    if (error.response.status === 403) return 'No tenés permiso para hacer esto.';
    if (error.response.status === 404) return 'No encontramos lo que buscabas.';
    if (error.response.status === 429) return 'Demasiados intentos. Esperá un momento e intentá de nuevo.';
  }
  return fallback;
};

export const isConflict = (error: unknown): boolean =>
  axios.isAxiosError(error) && error.response?.status === 409;
