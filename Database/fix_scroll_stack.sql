-- Pergaminos de mapa apilables: comprar 3 del mismo ocupa 1 casilla y muestra "3".
-- Idempotente (solo sube el limite si es menor a 20). Respaldar antes con mariadb-dump.
UPDATE cq_itemtype SET stack_limit = 20
WHERE (id BETWEEN 1060020 AND 1060039 OR id = 1060102) AND stack_limit < 20;
