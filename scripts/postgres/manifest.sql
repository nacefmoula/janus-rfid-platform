-- Contenu de la base, table par table : nombre de lignes et somme des empreintes de chaque ligne (l'ordre ne compte pas).
-- Lancé dans l'image de la sauvegarde puis après restauration : les deux listes doivent être identiques.
SET TimeZone = 'UTC';
SET DateStyle = 'ISO, YMD';
SET extra_float_digits = 1;
SELECT format('SELECT %L, count(*), coalesce(sum(hashtextextended(t::text, 0)::numeric), 0) FROM public.%I t', c.relname, c.relname)
FROM pg_catalog.pg_class c
JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind = 'r'
ORDER BY c.relname COLLATE "C" \gexec
