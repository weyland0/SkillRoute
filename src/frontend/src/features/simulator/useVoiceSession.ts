import { useEffect, useRef, useState } from "react";
import { problemMessage } from "../../shared/api";
import { request } from "../../shared/api";
export type VoiceSettings = {
  maxAudioBytes: number;
  minSeconds: number;
  maxSeconds: number;
  mimeTypes: string[];
  provider: string;
};
export type VoiceState =
  | "idle"
  | "requesting"
  | "recording"
  | "stopping"
  | "transcribing"
  | "speaking"
  | "error";
const microphoneError = (e: unknown) => {
  const name = e instanceof DOMException ? e.name : "";
  return name === "NotAllowedError" || name === "SecurityError"
    ? "Доступ к микрофону запрещён. Разрешите его в браузере или используйте текст."
    : name === "NotFoundError"
      ? "Микрофон не найден. Подключите устройство или используйте текст."
      : name === "NotReadableError"
        ? "Микрофон занят или недоступен. Проверьте устройство или используйте текст."
        : "Не удалось записать голос. Проверьте микрофон или продолжите текстом.";
};
export function useVoiceSession(
  id: string,
  enabled: boolean,
  onTranscript: (text: string, auto: boolean) => Promise<void>,
) {
  const [mode, setMode] = useState<"text" | "voice">("text");
  const modeRef = useRef(mode);
  modeRef.current = mode;
  const [state, setState] = useState<VoiceState>("idle");
  const stateRef = useRef<VoiceState>("idle");
  const changeState = (s: VoiceState) => {
    stateRef.current = s;
    setState(s);
  };
  const [settings, setSettings] = useState<VoiceSettings | null>(null);
  const [settingsRevision, setSettingsRevision] = useState(0);
  const [error, setError] = useState("");
  const [seconds, setSeconds] = useState(0);
  const [confirmText, setConfirmText] = useState(false);
  const confirmRef = useRef(false);
  confirmRef.current = confirmText;
  const transcript = useRef(onTranscript);
  transcript.current = onTranscript;
  const epoch = useRef(0);
  const alive = useRef(false);
  const recorder = useRef<MediaRecorder | null>(null);
  const stream = useRef<MediaStream | null>(null);
  const abort = useRef<AbortController | null>(null);
  const timeout = useRef<ReturnType<typeof setTimeout> | null>(null);
  const ticker = useRef<ReturnType<typeof setInterval> | null>(null);
  const [voices, setVoices] = useState<SpeechSynthesisVoice[]>([]);
  const [voiceURI, setVoiceURI] = useState("");
  const [rate, setRate] = useState(1);
  const [speakingId, setSpeakingId] = useState("");
  const utterance = useRef<SpeechSynthesisUtterance | null>(null);
  const speechAvailable =
    typeof window !== "undefined" &&
    "speechSynthesis" in window &&
    "SpeechSynthesisUtterance" in window;
  const selectedVoice =
    voices.find((v) => v.voiceURI === voiceURI) ?? voices[0];
  function clearTimers() {
    if (timeout.current) clearTimeout(timeout.current);
    if (ticker.current) clearInterval(ticker.current);
    timeout.current = null;
    ticker.current = null;
  }
  function stopTracks() {
    stream.current?.getTracks().forEach((track) => {
      track.onended = null;
      track.stop();
    });
    stream.current = null;
  }
  function stopSpeech(quiet = false) {
    if (utterance.current) {
      utterance.current.onend = null;
      utterance.current.onerror = null;
      utterance.current = null;
    }
    if (speechAvailable) window.speechSynthesis.cancel();
    if (!quiet) {
      setSpeakingId("");
      if (stateRef.current === "speaking") changeState("idle");
    }
  }
  function cancel(quiet = false) {
    epoch.current++;
    clearTimers();
    abort.current?.abort();
    abort.current = null;
    if (recorder.current) {
      const r = recorder.current;
      r.ondataavailable = null;
      r.onstop = null;
      r.onerror = null;
      if (r.state !== "inactive") r.stop();
      recorder.current = null;
    }
    stopTracks();
    stopSpeech(quiet);
    if (!quiet) {
      changeState("idle");
      setSeconds(0);
      setError("");
    }
  }
  useEffect(() => {
    alive.current = true;
    let active = true;
    if (enabled)
      request<VoiceSettings>("/simulator/voice-settings")
        .then((x) => {
          if (active) setSettings(x);
        })
        .catch((e) => {
          if (active) setError(problemMessage(e));
        });
    return () => {
      active = false;
      alive.current = false;
      cancel(true);
    };
  }, [id, enabled, settingsRevision]);
  useEffect(() => {
    const hidden = () => {
      if (
        document.hidden &&
        ["requesting", "recording", "stopping", "transcribing"].includes(
          stateRef.current,
        )
      )
        cancel();
    };
    const leave = () => cancel(true);
    document.addEventListener("visibilitychange", hidden);
    window.addEventListener("pagehide", leave);
    return () => {
      document.removeEventListener("visibilitychange", hidden);
      window.removeEventListener("pagehide", leave);
    };
  }, []);
  useEffect(() => {
    if (!speechAvailable) return;
    const update = () =>
      setVoices(
        window.speechSynthesis
          .getVoices()
          .filter((v) => /^ru(?:-|$)/i.test(v.lang)),
      );
    update();
    window.speechSynthesis.addEventListener("voiceschanged", update);
    return () =>
      window.speechSynthesis.removeEventListener("voiceschanged", update);
  }, [speechAvailable]);
  function speak(message: { id: string; content: string }, auto = false) {
    if (
      !alive.current ||
      (auto && modeRef.current !== "voice") ||
      ["requesting", "recording", "stopping", "transcribing"].includes(
        stateRef.current,
      )
    )
      return;
    stopSpeech();
    if (!speechAvailable || !selectedVoice) {
      setError(
        "Русская озвучка недоступна. Установите русский голос в системе; текстовый диалог работает.",
      );
      return;
    }
    const u = new SpeechSynthesisUtterance(message.content);
    u.lang = "ru-RU";
    u.voice = selectedVoice;
    u.rate = rate;
    const ownEpoch = epoch.current;
    utterance.current = u;
    u.onend = () => {
      if (
        alive.current &&
        ownEpoch === epoch.current &&
        utterance.current === u
      ) {
        setSpeakingId("");
        changeState("idle");
      }
    };
    u.onerror = () => {
      if (
        alive.current &&
        ownEpoch === epoch.current &&
        utterance.current === u &&
        window.speechSynthesis.speaking === false
      ) {
        setSpeakingId("");
        changeState("error");
        setError(
          "Не удалось озвучить ответ. Его можно прочитать в переписке или прослушать повторно.",
        );
      }
    };
    setError("");
    setSpeakingId(message.id);
    changeState("speaking");
    try {
      window.speechSynthesis.speak(u);
    } catch {
      utterance.current = null;
      setSpeakingId("");
      changeState("error");
      setError(
        "Не удалось озвучить ответ. Прочитайте его в переписке или повторите воспроизведение.",
      );
    }
  }
  function switchMode(next: "voice" | "text") {
    cancel();
    modeRef.current = next;
    setMode(next);
    if (next === "voice" && !settings) setSettingsRevision((x) => x + 1);
  }
  function stop() {
    if (recorder.current?.state === "recording") {
      clearTimers();
      changeState("stopping");
      recorder.current.stop();
      stopTracks();
    }
  }
  async function start() {
    if (
      !settings ||
      !enabled ||
      ["requesting", "recording", "stopping", "transcribing"].includes(
        stateRef.current,
      )
    )
      return;
    cancel();
    const generation = epoch.current;
    changeState("requesting");
    setError("");
    if (
      !window.isSecureContext ||
      !navigator.mediaDevices?.getUserMedia ||
      typeof MediaRecorder === "undefined"
    ) {
      changeState("error");
      setError(
        "Запись голоса не поддерживается. Используйте HTTPS, совместимый браузер или текст.",
      );
      return;
    }
    const mime = settings.mimeTypes.find((t) =>
      MediaRecorder.isTypeSupported(t),
    );
    if (!mime) {
      changeState("error");
      setError(
        "Браузер не поддерживает совместимый формат записи. Продолжите текстом.",
      );
      return;
    }
    try {
      const media = await navigator.mediaDevices.getUserMedia({ audio: true });
      if (!alive.current || generation !== epoch.current) {
        media.getTracks().forEach((t) => t.stop());
        return;
      }
      stream.current = media;
      const r = new MediaRecorder(media, { mimeType: mime });
      recorder.current = r;
      let chunks: Blob[] = [];
      let size = 0;
      const started = performance.now();
      const fail = (message: string) => {
        if (generation !== epoch.current) return;
        cancel();
        setError(message);
        changeState("error");
      };
      media.getAudioTracks().forEach((t) => {
        t.onended = () =>
          fail("Микрофон отключён. Повторите запись или продолжите текстом.");
      });
      r.onerror = () =>
        fail("Запись прервана. Повторите запись или используйте текст.");
      r.ondataavailable = (event) => {
        if (generation !== epoch.current || !event.data.size) return;
        size += event.data.size;
        if (size > settings.maxAudioBytes) {
          fail(
            "Запись превышает допустимый размер. Запишите более короткую реплику.",
          );
          return;
        }
        chunks.push(event.data);
      };
      r.onstop = async () => {
        clearTimers();
        stopTracks();
        recorder.current = null;
        if (!alive.current || generation !== epoch.current) return;
        const elapsed = (performance.now() - started) / 1000;
        const type = (r.mimeType || mime).split(";")[0];
        const extension =
          type === "audio/webm"
            ? ".webm"
            : type === "audio/ogg"
              ? ".ogg"
              : type === "audio/mp4"
                ? ".mp4"
                : "";
        const blob = new Blob(chunks, { type });
        chunks = [];
        if (
          !extension ||
          !blob.size ||
          elapsed < settings.minSeconds ||
          blob.size > settings.maxAudioBytes
        ) {
          setError(
            "Запись слишком короткая, пустая или слишком большая. Повторите реплику.",
          );
          changeState("error");
          return;
        }
        const controller = new AbortController();
        abort.current = controller;
        changeState("transcribing");
        try {
          const form = new FormData();
          form.append("file", blob, "recording" + extension);
          const result = await request<{ text: string; language: string }>(
            `/simulator/sessions/${id}/transcriptions`,
            "POST",
            form,
            { signal: controller.signal },
          );
          if (
            !alive.current ||
            generation !== epoch.current ||
            controller.signal.aborted
          )
            return;
          if (!result.text?.trim()) throw new Error("empty");
          changeState("idle");
          await transcript.current(result.text.trim(), !confirmRef.current);
        } catch (e) {
          if (
            alive.current &&
            generation === epoch.current &&
            !controller.signal.aborted
          ) {
            setError(
              e instanceof Error && e.message === "empty"
                ? "Речь не распознана. Повторите запись."
                : problemMessage(e),
            );
            changeState("error");
          }
        } finally {
          if (abort.current === controller) abort.current = null;
        }
      };
      r.start(250);
      changeState("recording");
      setSeconds(0);
      ticker.current = setInterval(
        () =>
          setSeconds(
            Math.min(settings.maxSeconds, (performance.now() - started) / 1000),
          ),
        100,
      );
      timeout.current = setTimeout(stop, settings.maxSeconds * 1000);
    } catch (e) {
      if (alive.current && generation === epoch.current) {
        cancel();
        setError(microphoneError(e));
        changeState("error");
      }
    }
  }
  const captureBusy = [
    "requesting",
    "recording",
    "stopping",
    "transcribing",
  ].includes(state);
  return {
    mode,
    state,
    settings,
    error,
    seconds,
    confirmText,
    setConfirmText,
    voices,
    voiceURI,
    setVoiceURI,
    rate,
    setRate,
    speakingId,
    speechAvailable,
    captureBusy,
    switchMode,
    start,
    stop,
    cancel: () => cancel(),
    stopSpeech: () => stopSpeech(),
    speak,
  };
}
