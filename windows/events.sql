SELECT id,ts,coalesce(thread_id,''),CASE
      WHEN target='codex_api::endpoint::responses_websocket' THEN CASE
      WHEN instr(feedback_log_body,'successfully connected to Responses WebSocket') THEN 1
      WHEN instr(feedback_log_body,'failed to connect to Responses WebSocket') THEN 3
      WHEN instr(feedback_log_body,'connecting to Responses WebSocket') THEN 5 END
      WHEN target='codex_core::client' AND instr(feedback_log_body,'falling back to HTTP') THEN 4
      WHEN target='codex_http_client::client' AND instr(feedback_log_body,'transport="responses_http"') THEN 2
      WHEN target='feedback_tags' AND instr(feedback_log_body,'transport="responses_websocket"') AND instr(feedback_log_body,'websocket.warmup=false') THEN 6
      WHEN target='feedback_tags' AND instr(feedback_log_body,'transport="responses_http"') THEN 7 END AS kind
      FROM logs WHERE id>$last AND ts>=unixepoch()-259200 AND target IN ('codex_api::endpoint::responses_websocket','codex_core::client','codex_http_client::client','feedback_tags') AND kind IS NOT NULL ORDER BY id
