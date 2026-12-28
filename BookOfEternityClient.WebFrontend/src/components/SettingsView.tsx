import { useCallback, useEffect, useRef, useState } from 'react';
import { browserApi } from '../api/client';
import type { BrowserClientSettingsDto, BrowserClientSettingsUpdateRequest, BrowserMainMenuDto } from '../api/contracts';
import { isSuccess, useShell } from '../context/ShellContext';
import { toPlayerFacingText } from '../utils/playerCopy';
import { createSettingsWriteNoticeTracker, mergeSettingsPatch, type SettingsWriteNotice } from '../utils/settingsPersistenceNotice';
import { executeBrowserSaveCreation, type SavePersistenceNotice } from '../utils/savePersistenceNotice';
import { executeBrowserLoad } from '../utils/loadPersistenceNotice';
import { AudioPanel } from './AudioPanel';

export function SettingsView() {
  const { readyState, menu, advancedEnabled, setAdvancedEnabled, setActiveRoute, loadBrowserState, beginReviewerSettingPublication, blockSaveContinuation, refreshAfterSave, beginLoad, isLoadCurrent, finishLoad, isLoadInProgress, refreshAfterLoad, blockLoadContinuation, reportLoadNotice } = useShell();
  const [settings, setSettings] = useState<BrowserClientSettingsDto | null>(null);
  const [persistenceNotice, setPersistenceNotice] = useState<SettingsWriteNotice | null>(null);
  const [reviewerPending, setReviewerPending] = useState(false);
  const [reviewerPublicationEpoch, setReviewerPublicationEpoch] = useState(0);
  const observedReviewerPublicationEpoch = useRef(0);
  const writeScope = useRef({ generation: 0 });
  const persistenceTracker = useRef(createSettingsWriteNoticeTracker(writeScope.current));
  const pendingPatch = useRef<BrowserClientSettingsUpdateRequest>({});
  const pendingUpdate = useRef(false);
  const settingsWriteQueue = useRef<Promise<void>>(Promise.resolve());
  const [saveNotice, setSaveNotice] = useState('');
  const [creatingSave, setCreatingSave] = useState(false);
  const [loadingSaveId, setLoadingSaveId] = useState<string | null>(null);
  const updateQueue = useRef<ReturnType<typeof setTimeout> | null>(null);
  const isMountedRef = useRef(true);
  const saveContinuationBlocked = useRef(false);

  const invalidatePendingSettings = useCallback(() => {
    writeScope.current.generation++;
    persistenceTracker.current.invalidate();
    if (updateQueue.current) clearTimeout(updateQueue.current);
    updateQueue.current = null;
    pendingPatch.current = {};
    pendingUpdate.current = false;
    if (isMountedRef.current) setReviewerPending(false);
  }, []);

  useEffect(() => {
    isMountedRef.current = true;
    return () => {
      isMountedRef.current = false;
      invalidatePendingSettings();
    };
  }, [invalidatePendingSettings]);

  useEffect(() => {
    const narrowCompleted = observedReviewerPublicationEpoch.current !== reviewerPublicationEpoch;
    observedReviewerPublicationEpoch.current = reviewerPublicationEpoch;
    if (!pendingUpdate.current) {
      if (readyState && isSuccess(readyState.settings)) setSettings(readyState.settings.data);
      // Only a narrow success re-reads the guarded shell without a changed
      // readyState. Failures and warnings retain their original display while
      // the required full reconciliation is still in flight.
      else if (narrowCompleted) setSettings(null);
    }
  }, [readyState, reviewerPublicationEpoch]);

  const debouncedUpdate = useCallback((patch: BrowserClientSettingsUpdateRequest, immediate = false) => {
    const request = persistenceTracker.current.begin();
    pendingUpdate.current = true;
    pendingPatch.current = mergeSettingsPatch(pendingPatch.current, patch);
    if (updateQueue.current) clearTimeout(updateQueue.current);
    const dispatch = () => {
      const combined = pendingPatch.current;
      pendingPatch.current = {};
      updateQueue.current = null;
      // Serialize admitted patches so an earlier request cannot commit after a later one.
      // Cancel only unsent work when this mount/session loses ownership.
      // An already-sent request may still commit; response invalidation is not rollback.
      settingsWriteQueue.current = settingsWriteQueue.current.catch(() => undefined).then(() => {
        if (!persistenceTracker.current.canDispatch(request)) return;
        const reviewerOnly = Object.keys(combined).length === 1 &&
          typeof combined.mortalIndependentReviewerEnabled === 'boolean';
        const reviewerPublication = reviewerOnly ? beginReviewerSettingPublication?.() : undefined;
        return browserApi.updateClientSettings(combined).then((result) => {
          persistenceTracker.current.resolve(request, result, (writeNotice) => {
            pendingUpdate.current = false;
            setReviewerPending(false);
            setPersistenceNotice(writeNotice);
            if (reviewerOnly && result.ok && writeNotice.kind === 'saved' &&
                result.data.mortalIndependentReviewerEnabled === combined.mortalIndependentReviewerEnabled &&
                reviewerPublication !== undefined) {
              // Effective local display follows the guarded shared shell,
              // not an old-generation POST DTO. A retired origin must not
              // start another full refresh into the new book.
              reviewerPublication?.(result.data.mortalIndependentReviewerEnabled,
                () => persistenceTracker.current.isCurrent(request));
              setReviewerPublicationEpoch(epoch => epoch + 1);
              return;
            }
            setSettings(result.ok ? result.data : null);
            void loadBrowserState(() => persistenceTracker.current.isCurrent(request));
          });
        }, () => {
          persistenceTracker.current.interrupted(request, (writeNotice) => {
            pendingUpdate.current = false;
            setReviewerPending(false);
            setPersistenceNotice(writeNotice);
            setSettings(null);
            void loadBrowserState(() => persistenceTracker.current.isCurrent(request));
          });
        });
      });
    };
    if (immediate) dispatch();
    else updateQueue.current = setTimeout(dispatch, 500);
  }, [loadBrowserState, beginReviewerSettingPublication]);

  async function createManualSave() {
    if (saveContinuationBlocked.current || isLoadInProgress?.() || creatingSave || loadingSaveId !== null) return;
    setCreatingSave(true);
    setSaveNotice('Создаём ручное сохранение…');
    const applyNotice = (notice: SavePersistenceNotice) => {
      if (isMountedRef.current) setSaveNotice(notice.kind === 'follow-up' && notice.createdSaveId
        ? `${notice.message} Созданное сохранение: ${notice.createdSaveId}` : notice.message);
    };
    const stopContinuation = (notice: SavePersistenceNotice) => {
      saveContinuationBlocked.current = true;
      invalidatePendingSettings();
      blockSaveContinuation?.(notice);
    };
    try {
      await executeBrowserSaveCreation(() => browserApi.createSave({ saveName: null }), applyNotice, stopContinuation, async createdSaveId => {
        if (!isMountedRef.current || !refreshAfterSave) return false;
        return refreshAfterSave(createdSaveId, () => isMountedRef.current);
      });
    } finally {
      if (isMountedRef.current) {
        setCreatingSave(false);
      }
    }
  }

  async function loadSaveSlot(slot: BrowserMainMenuDto['saves'][number]) {
    if (saveContinuationBlocked.current || creatingSave) return;
    const owner = beginLoad?.();
    if (!owner) return;
    invalidatePendingSettings();
    const generation = writeScope.current.generation;
    const ownsLoad = () => isMountedRef.current && writeScope.current.generation === generation && Boolean(isLoadCurrent?.(owner));
    setSettings(null);
    setLoadingSaveId(slot.saveId);
    setSaveNotice('Загружаем выбранное сохранение…');
    try {
      await executeBrowserLoad(() => browserApi.loadSave({ saveId: slot.saveId, operationId: owner.operationId, expectedGeneration: menu?.loadGeneration ?? null }), ownsLoad,
        notice => setSaveNotice(notice.message), notice => {
          saveContinuationBlocked.current = true;
          invalidatePendingSettings();
          blockLoadContinuation?.(notice);
        },
        (established, allowNoActive, state) => refreshAfterLoad?.(established, ownsLoad, allowNoActive, state) ?? Promise.resolve(false),
        () => setActiveRoute('game'), notice => reportLoadNotice?.(notice), { operationId: owner.operationId,
          complete: establishedGeneration => browserApi.completeLoad({ operationId: owner.operationId, establishedGeneration, refreshConfirmed: true }),
          cancel: establishedGeneration => browserApi.cancelLoad({ operationId: owner.operationId, establishedGeneration, refreshConfirmed: false }) });
    } finally {
      if (isMountedRef.current && writeScope.current.generation === generation) setLoadingSaveId(null);
      finishLoad?.(owner);
    }
  }

  if (!settings) {
    return <div className="settings-view">
      {saveNotice && <p className="composer-notice" role="status">{saveNotice}</p>}
      {persistenceNotice && <p className="composer-notice" role="status">{persistenceNotice.message}</p>}
      <p className="block-text--muted">{persistenceNotice || saveNotice ? 'Текущие настройки требуют обновления.' : 'Загрузка настроек…'}</p>
    </div>;
  }

  const canCreateSave = Boolean(menu?.session.gameSessionExists && menu.session.hasReadableSoul && menu.session.canStartBrowserWrite);
  const createSaveDisabledReason = !menu?.session.gameSessionExists
    ? 'Активная глава не найдена. Начните игру или загрузите существующее сохранение.'
    : !menu.session.hasReadableSoul
      ? 'Текущую душу не удалось прочитать. Сохранение сейчас небезопасно.'
      : !menu.session.canStartBrowserWrite
        ? 'Книга занята текущим ходом или локальной операцией. Дождитесь завершения действия.'
        : '';

  return (
    <fieldset className="settings-view" disabled={loadingSaveId !== null || creatingSave} style={{ border: 0, padding: 0, margin: 0, minWidth: 0 }}>
      {persistenceNotice && <p className="composer-notice" role="status">{persistenceNotice.message}</p>}
      <section className="settings-card">
        <h3>⚙️ Основные</h3>
        <div className="settings-row">
          <label>Язык книги</label>
          <select
            value={settings.language.value}
            onChange={(e) => {
              setSettings({ ...settings, language: { ...settings.language, value: e.target.value } });
              debouncedUpdate({ language: e.target.value });
            }}
          >
            {settings.language.choices.map((c) => (
              <option key={c.value} value={c.value}>{c.label}</option>
            ))}
          </select>
        </div>
        <div className="settings-row">
          <label>Сложность</label>
          <select
            value={settings.difficulty.value}
            onChange={(e) => {
              setSettings({ ...settings, difficulty: { ...settings.difficulty, value: e.target.value } });
              debouncedUpdate({ difficulty: e.target.value });
            }}
          >
            {settings.difficulty.choices.map((c) => (
              <option key={c.value} value={c.value}>{c.label}</option>
            ))}
          </select>
        </div>
        <div className="settings-row">
          <label>Показывать мысли ГМа</label>
          <input
            type="checkbox"
            checked={settings.showGmThoughts}
            onChange={(e) => { setSettings({ ...settings, showGmThoughts: e.target.checked }); debouncedUpdate({ showGmThoughts: e.target.checked }); }}
          />
        </div>
        <div className="settings-row">
          <label htmlFor="mortal-independent-reviewer">Независимый проверяющий ГМа (мир смертных)</label>
          <input id="mortal-independent-reviewer"
            type="checkbox"
            aria-label="Независимый проверяющий ГМа"
            checked={settings.mortalIndependentReviewerEnabled}
            disabled={reviewerPending}
            aria-busy={reviewerPending}
            onChange={(e) => {
              // The reviewer changes acceptance of the next eligible turn.
              // Do not show an uncommitted choice as if it were effective.
              setReviewerPending(true);
              debouncedUpdate({ mortalIndependentReviewerEnabled: e.target.checked }, true);
            }}
          />
          {reviewerPending && <span className="block-text--muted" role="status">Сохраняется выбор проверяющего. Дождитесь подтверждения.</span>}
        </div>
        <p className="block-text--muted">Следующие подходящие ходы проверяются отдельно через мост ГМа. Без действительного вердикта ход не принимается.</p>
      </section>

      <AudioPanel writeScope={writeScope.current} />

      <section className="settings-card" aria-labelledby="browser-saves-title">
        <h3 id="browser-saves-title">Сохранения</h3>
        <p className="block-text--muted">
          Здесь можно выбрать локальную запись и вернуться к ней без выхода в главное меню.
        </p>
        <div className="settings-save-actions">
          <button
            type="button"
            className="launcher-secondary-action"
            disabled={!canCreateSave || creatingSave || loadingSaveId !== null}
            onClick={() => void createManualSave()}
          >
            {creatingSave ? 'Сохраняем…' : 'Сохранить игру'}
          </button>
          {createSaveDisabledReason && <p className="block-text--muted">{createSaveDisabledReason}</p>}
        </div>
        <div className="launcher-save-list settings-save-list">
          {menu?.saves && menu.saves.length > 0 ? menu.saves.map((slot) => (
            <article key={slot.saveId} className="launcher-save-card">
              <div>
                <h4>{toPlayerFacingText(slot.displayName, 'Сохранение')}</h4>
                <p>{toPlayerFacingText(slot.description, 'Локальная запись готова к загрузке.')}</p>
              </div>
              <dl className="kv-list">
                <div><dt>Тип</dt><dd>{toPlayerFacingText(slot.scopeLabel, 'сохранение')}</dd></div>
                <div><dt>Герой</dt><dd>{slot.characterName || 'не указан'}</dd></div>
                <div><dt>Ход</dt><dd>{toPlayerFacingText(slot.turnLabel, 'ход уточняется')}</dd></div>
              </dl>
              <button type="button" className="launcher-secondary-action" disabled={loadingSaveId !== null} onClick={() => void loadSaveSlot(slot)}>
                {loadingSaveId === slot.saveId ? 'Загружаем…' : 'Загрузить сохранение'}
              </button>
            </article>
          )) : <p className="muted">Сохранений пока нет. Когда локальная книга найдёт ручные или автоматические записи, они появятся здесь.</p>}
        </div>
        {saveNotice && <p className="composer-notice">{saveNotice}</p>}
      </section>

      <section className="settings-card">
        <h3>♿ Доступность</h3>
        <div className="settings-row">
          <label>Размер шрифта</label>
          <input
            type="range"
            min="80"
            max="200"
            step="1"
            value={settings.accessibility.fontScalePercent}
            onChange={(e) => {
              const v = Number(e.target.value);
              setSettings({ ...settings, accessibility: { ...settings.accessibility, fontScalePercent: v } });
              debouncedUpdate({ browserFontScalePercent: v });
            }}
          />
          <span>{settings.accessibility.fontScalePercent}%</span>
        </div>
        <div className="settings-row">
          <label>Масштаб интерфейса</label>
          <input
            type="range"
            min="80"
            max="200"
            step="1"
            value={settings.accessibility.uiScalePercent}
            onChange={(e) => {
              const v = Number(e.target.value);
              setSettings({ ...settings, accessibility: { ...settings.accessibility, uiScalePercent: v } });
              debouncedUpdate({ browserUiScalePercent: v });
            }}
          />
          <span>{settings.accessibility.uiScalePercent}%</span>
        </div>
        <div className="settings-row">
          <label>Уменьшить анимации</label>
          <input
            type="checkbox"
            checked={settings.accessibility.reducedMotion}
            onChange={(e) => { setSettings({ ...settings, accessibility: { ...settings.accessibility, reducedMotion: e.target.checked } }); debouncedUpdate({ browserReducedMotion: e.target.checked }); }}
          />
        </div>
      </section>

      <section className="settings-card">
        <h3>🔧 Расширенный режим</h3>
        <div className="settings-row">
          <label>Показывать технические данные</label>
          <input
            type="checkbox"
            checked={advancedEnabled}
            onChange={() => setAdvancedEnabled((v) => !v)}
          />
        </div>
        <p className="block-text--muted">Включает доступ к полному каталогу команд, JSON-блокам и диагностике.</p>
      </section>

      <section className="settings-card">
        <h3>ℹ️ Информация</h3>
        <div className="settings-row">
          <label>Сессия</label>
          <span className="settings-value">{settings.locality.sessionLabel}</span>
        </div>
        <div className="settings-row">
          <label>ГМ-мост</label>
          <span className="settings-value">{settings.locality.gmBridgeLabel}</span>
        </div>
        <p className="block-text--muted">{settings.locality.safetySummary}</p>
      </section>
    </fieldset>
  );
}
