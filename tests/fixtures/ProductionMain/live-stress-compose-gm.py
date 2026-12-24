import json,hashlib,datetime,sys
from pathlib import Path
out=Path(__file__).resolve().parent
n=int(sys.argv[1]); x=json.loads((out/f'gm-inspect-{n}.json').read_text());h=x['Request'];r=json.loads(x['GameRequest'].lstrip('\ufeff'));base=Path(h['SessionPath']);ident=h['TurnIdentity']
expected_base=Path(json.loads((out/'resume-base.json').read_text())['BasePath']) if (out/'resume-base.json').exists() else out/'play'
assert base==expected_base/'game_session' and h['Kind']=='turn' and ident=={k:r[k] for k in ('sessionId','requestId','turnNumber')} and ident['turnNumber']==n
sha=lambda p: hashlib.sha256(p.read_bytes()).hexdigest()
assert sha(base/'input/turn_request.json')==h['RequestSHA256']
content=json.loads((out/f'gm-content-{n}.json').read_text());assert content['requestId']==ident['requestId'] and content['action']==r['playerAction']
control=r['progressionControl'];assert control['currentRealm']=='Chaos Sea' and not control['afterlifeCatchupRequired']
assert [control[k] for k in ('chaosSeaCyclesExpectedThisTurn','guardianProjectCyclesExpectedThisTurn','residentAgencyCyclesExpectedThisTurn')]==[1,1,1]
assert not any(control[k] for k in ('worldCyclesAlreadyPendingBeforeTurn','factionCyclesAlreadyPendingBeforeTurn','shiningAbodeCyclesExpectedThisTurn','shiningFactionCyclesExpectedThisTurn','shiningTradeCyclesExpectedThisTurn'))
g=json.loads((base/'game_state/meta/guardians.json').read_text(encoding='utf-8-sig'))['guardians'][0];assert g['displayName']=='Элиара Последней Раны' and g['guardianId']=='guard_system_elyara_001';assert g['abode']['name']=='Лазарет Незаживающего Света'
gp=base/'game_state/meta/guardian_projects.json'
assert not gp.exists() or not json.loads(gp.read_text(encoding='utf-8-sig'))['activeProjects']
now=datetime.datetime.now(datetime.timezone.utc).isoformat().replace('+00:00','Z');tag=ident['requestId'][:12]
files=['game_state/meta/guardian_thought_journal.json','game_state/meta/afterlife_chronicles.json','game_state/control/progression_report.json','output/narrative_response.json','output/debug_logs.json','output/interface_updates.json']
journal={'guardianThoughtJournalUpdates':[{'entryId':'elyara_stress_'+tag,'guardianId':g['guardianId'],'turn':n,'timestamp':now,'title':content['title'],'summary':content['thought']}]}
chronicle={'afterlifeChronicleUpdates':[{'chronicleId':'chronicle_elyara_stress_'+tag,'scopeType':'guardian_scene','scopeId':g['guardianId'],'displayName':content['title'],'lastEventsDescription':content['event'],'persistentConsequences':[content['consequence']],'openThreads':[content['thread']],'lastUpdatedTurn':n}]}
progress={'progressionProcessingReport':{**ident,'worldCyclesProcessed':0,'factionCyclesProcessed':0,'chaosSeaCyclesProcessed':1,'guardianProjectCyclesProcessed':1,'residentAgencyCyclesProcessed':1,'shiningAbodeCyclesProcessed':0,'shiningFactionCyclesProcessed':0,'shiningTradeCyclesProcessed':0,'newLastWorldSimulationTimeInMinutes':control['lastWorldSimulationTimeInMinutes'],'newLastFactionSimulationTimeInMinutes':control['lastFactionSimulationTimeInMinutes'],'newLastChaosSeaSimulationOrdinal':control['nextChaosSeaTurnOrdinal'],'newLastGuardianProjectCycleOrdinal':control['nextGuardianProjectCycleOrdinal'],'newLastResidentAgencyCycleOrdinal':control['nextResidentAgencyCycleOrdinal'],'newLastShiningAbodeCycleOrdinal':control['lastShiningAbodeCycleOrdinal'],'newLastShiningFactionCycleOrdinal':control['lastShiningFactionCycleOrdinal'],'newLastShiningTradeCycleOrdinal':control['lastShiningTradeCycleOrdinal'],'afterlifeCatchupProcessed':False,'afterlifeCatchupSummaryEventsProcessed':0}}
reason=f'''## NPC Scope
- Mode: Guardian-centric
- Files changed: {', '.join(files)}
- Relevant actors: Элиара Последней Раны
- Why relevant: Хранительница отвечает на прямо адресованный ей вопрос души.
- Actors outside scope: none
- Why outside scope: в текущей сцене иных действующих акторов или активных проектов нет.

## Actor Brain 2.0
### Элиара Последней Раны
- Текущая локация / Current location: берег у Лазарета Незаживающего Света, остаётся там рядом с душой.
- Ситуация: {content['situation']}
- Данные профиля: Healing, Mercy-Wound Healer, Tender but Unflinching; ценности исцеления, милости и памяти шрама; настроение welcoming.
- Мотивация: {content['motivation']}
- Ограничения: {content['limits']}
- Мысли: {content['thought']}
- Варианты стратегий:
  1. {content['strategy1']}
  2. {content['strategy2']}
- Выбранная стратегия: {content['selected']}
- Почему альтернативы отвергнуты: {content['why']}
- Действия: {content['event']}
- Изменения состояния: guardianThoughtJournalUpdates в game_state/meta/guardian_thought_journal.json; afterlifeChronicleUpdates в game_state/meta/afterlife_chronicles.json; progressionProcessingReport в game_state/control/progression_report.json. Нет расхода, перемещения или нового механического эффекта.

## Оценка циклов
- Море Хаоса: один цикл оценён, здесь нет нового основания для отдельного конфликта.
- Проекты Хранителя: один цикл оценён, активных проектов нет.
- Агентность жителей: один цикл оценён, материализованных жителей нет.
- Иные контуры и догоняющая симуляция не запрошены.
'''
values=[journal,chronicle,progress,{'response':content['narrative'],'timestamp':now},{'gm_thoughts_markdown':reason,'timestamp':now},{'dialogueOptions':[{'text':v,'category':'neutral'} for v in content['options']],'timestamp':now}]
writes=[{'Path':p,'ExpectedSHA256':sha(base/p) if (base/p).exists() else 'missing','Data':d} for p,d in zip(files,values)]
packet=out/f'gm-authored-turn-{n}.json';assert not packet.exists();packet.write_text(json.dumps({'Completion':'turn','Writes':writes,'FilesModified':files},ensure_ascii=False,indent=2)+'\n');print(h['QueueId'],ident)
