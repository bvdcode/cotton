import { z } from "zod";
import { getValidated, httpClient } from "./httpClient";
import { baseDtoSchema, metadataSchema } from "./schemas/node";

const sharedLinkFields = baseDtoSchema.extend({
  token: z.string().min(1),
  name: z.string(),
  expiresAt: z.iso.datetime({ offset: true }).nullable(),
  metadata: metadataSchema,
});

const sharedLinkSchema = z.discriminatedUnion("kind", [
  sharedLinkFields.extend({ kind: z.literal("Folder") }),
  sharedLinkFields.extend({
    kind: z.literal("File"),
    contentType: z.string(),
  }),
]);

export type SharedLink = z.infer<typeof sharedLinkSchema>;

export const sharedLinksApi = {
  list: (includeExpired: boolean, signal: AbortSignal) =>
    getValidated("/share-links", z.array(sharedLinkSchema), {
      params: { includeExpired },
      signal,
    }),
  revoke: async ({ kind, id }: Pick<SharedLink, "kind" | "id">) => {
    await httpClient.post(`/share-links/${kind}/${id}/revoke`);
  },
};
