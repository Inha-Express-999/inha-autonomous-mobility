"use strict";
const $ = id => document.getElementById(id);
const NS = "http://www.w3.org/2000/svg";
const colors = {V01:"#1677FF",V02:"#7C5CE7",V03:"#10A895"};
const icon = name => `<svg class="icon" aria-hidden="true"><use href="./icons.svg#${name}"></use></svg>`;
const policyNames={fifo:"FIFO",greedy:"Greedy",hungarian:"Hungarian"};
const phaseNames = {READY:"배차 대기",TO_PICKUP:"픽업 이동",TO_DROPOFF:"운송 중",MANEUVER:"저속 회차",RETURNING:"복귀 중",CHARGING:"충전 중"};
const reasons = {WAITING_FEASIBLE_VEHICLE:"가용 차량을 기다리고 있습니다",WAITING_BATTERY_CHARGE:"운행에 필요한 배터리를 충전하고 있습니다",BATTERY_CAPACITY_INSUFFICIENT:"완충해도 왕복 에너지가 부족합니다",NO_ROUND_TRIP_ROUTE:"왕복 경로를 찾을 수 없습니다",STOP_ACCESS_UNAVAILABLE:"거점 접근 조건을 확인하세요"};
let mapData, state, receivedAt = 0, selectedVehicle = null, mapView, initialView, stopTarget = "dropoff";
let planningTicket=0;
let crowd=null,crowdVisible=true,crowdPolling=false;
const roadElements=new Map(),crowdNames={CAUTION:"혼잡 주의",AVOID:"혼잡 회피"};
const crowdReasons={CROWD_AVOIDANCE:"혼잡 구간 우회",CROWD_SLOW_PASSAGE:"혼잡 구간 저속 통과",CROWD_CAUTION_COST:"혼잡 주의 구간 감속 반영"};
function crowdRouteText(v){const entries=v.route_unity?(v.route_crowd?[v.route_crowd]:[]):(v.route_crowd||[]).filter(e=>e.phase===v.phase);const reason=entries.map(e=>e.reason).find(r=>r==="CROWD_AVOIDANCE"||r==="CROWD_SLOW_PASSAGE");return reason?`${crowdReasons[reason]} (예상)`:"";}
let epoch = 0, polling = false, busy = false, timer, toastTimer, lastQueueKey = "", lastFleetKey = "";
const carElements = new Map();
const esc = value => String(value ?? "").replace(/[&<>"']/g, c => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
const nameOf = id => mapData?.stops.find(stop => stop.id === id)?.name || id || "복귀 거점 대기";
const clockText = seconds => {const total=Math.max(0,Math.floor(seconds)); return [Math.floor(total/3600),Math.floor(total/60)%60,total%60].map(n=>String(n).padStart(2,"0")).join(":");};
const duration = seconds => seconds >= 60 ? `${Math.floor(seconds/60)}분 ${Math.ceil(seconds%60)}초` : `${Math.ceil(seconds)}초`;
function toast(message) {$("toast").textContent=message; $("toast").classList.add("visible"); clearTimeout(toastTimer);toastTimer=setTimeout(()=>$("toast").classList.remove("visible"),3500);}
function connected(value) {document.body.classList.toggle("disconnected",!value);$("connection").textContent=value?"로컬 서버 연결됨":"연결 중단   재연결 중";}
async function api(path, body) {
  const response=await fetch(`/v1/demo/${path}`,{method:body===undefined?"GET":"POST",cache:"no-store",headers:body===undefined?{}:{"Content-Type":"application/json"},body:body===undefined?undefined:JSON.stringify(body),signal:AbortSignal.timeout(15000)});
  if (!response.ok) {let detail;try{detail=(await response.json()).detail;}catch{detail=response.statusText;}throw new Error(typeof detail==="string"?detail:`입력 조건을 확인하세요 (${response.status})`);}
  return response.json();
}
async function mutate(path,body) {
  if (busy) return null;
  busy=true; epoch++;
  document.querySelectorAll("form button,.scenario-panel button,#play,#reset,#speed,#planner,#dispatch,#crowd-routing").forEach(el=>el.disabled=true);
  try {const result=await api(path,body);connected(true);if(result.run_id)applyState(result);else applyState(await api("state"));return result;}
  catch(error){toast(error.message);throw error;}
  finally{busy=false;document.querySelectorAll("form button,.scenario-panel button,#play,#reset,#speed,#planner,#dispatch,#crowd-routing").forEach(el=>el.disabled=false);}
}
async function poll() {
  if(polling||busy)return;
  polling=true;const ticket=epoch;
  try{const next=await api("state");if(ticket===epoch){if(next.geometry_hash&&mapData?.geometry_hash!==next.geometry_hash){const updated=await api("map");if(ticket!==epoch)return;mapData=updated;clearPlanning();drawMap(mapData);lastFleetKey="";lastQueueKey="";}applyState(next);connected(true);}}
  catch{connected(false);}finally{polling=false;}
}
function element(tag,attrs,parent) {const node=document.createElementNS(NS,tag);for(const [key,value] of Object.entries(attrs))node.setAttribute(key,value);if(parent)parent.append(node);return node;}
const pointString = points => points.map(([x,y])=>`${x},${-y}`).join(" ");
function setView(view) {mapView=view;$("map").setAttribute("viewBox",view.join(" "));layoutStops();renderFrame();}
function zoom(factor,cx=.5,cy=.5){const [x,y,w,h]=mapView,nw=w*factor,nh=h*factor;if(nw<80||nw>initialView[2]*5)return;setView([x+(w-nw)*cx,y+(h-nh)*cy,nw,nh]);}
function drawMap(data) {
  const previousPickup=$("pickup").value,previousDropoff=$("dropoff").value;
  for(const id of ["areas","hubs","buildings","context-roads","roads","graph-nodes","stops","cars"])$(id).replaceChildren();
  $("pickup").replaceChildren();$("dropoff").replaceChildren();carElements.clear();
  const [minX,minY,maxX,maxY]=data.bounds;
  initialView=[minX,-maxY,maxX-minX,maxY-minY];setView([...initialView]);
  for(const area of data.areas||[]){const polygon=element("polygon",{points:pointString(area.points),class:area.kind},$("areas"));const title=element("title",{},polygon);title.textContent=area.name;if(area.kind==="field"){const points=area.points.slice(0,-1),x=points.reduce((a,p)=>a+p[0],0)/points.length,y=points.reduce((a,p)=>a+p[1],0)/points.length;const label=element("text",{x,y:-y,class:"area-label","text-anchor":"middle"},$("areas"));label.textContent=area.name;}}
  for(const hub of data.hubs||[]){if(data.stops.some(stop=>stop.id===hub.id))continue;const [x,y]=hub.position_xy_m,group=element("g",{"data-x":x,"data-y":-y,"data-hub":hub.id},$("hubs"));const text=element("text",{x:9,y:20},group);text.textContent=hub.name;const title=element("title",{},group);title.textContent="출발 복귀 가상 충전 거점 (통행 미검증)";}
  for(const building of data.buildings)element("polygon",{points:pointString(building.points)},$("buildings"));
  for(const road of data.context_roads)element("polyline",{points:pointString(road.points)},$("context-roads"));
  roadElements.clear();
  for(const road of data.roads){const line=element("polyline",{points:pointString(road.points),"data-road":road.road_id},$("roads"));roadElements.set(road.road_id,line);}
  for(const node of data.nodes||[]){const dot=element("circle",{cx:node.point[0],cy:-node.point[1],r:3},$("graph-nodes"));element("title",{},dot).textContent=node.id;}
  data.stops.forEach((stop,index)=>{
    const [x,y]=stop.point,group=element("g",{"data-stop":stop.id,"data-x":x,"data-y":-y,role:"button",tabindex:"0","aria-label":`${stop.name} 거점 선택`},$("stops"));
    const title=element("title",{},group);title.textContent=`${stop.name}   미검증 거점 후보`;
    // Alternate short label offsets without moving the actual stop geometry.
    const text=element("text",{x:8,y:index%2===0?-7:13},group);text.textContent=stop.name;
    const choose=()=>{clearPlanning();$(stopTarget).value=stop.id;toast(`${stopTarget==="pickup"?"출발":"도착"} 거점: ${stop.name}`);stopTarget=stopTarget==="pickup"?"dropoff":"pickup";};
    group.addEventListener("click",choose);group.addEventListener("keydown",event=>{if(event.key==="Enter"||event.key===" "){event.preventDefault();choose();}});
  });
  for(const id of Object.keys(colors)){
    const group=element("g",{"data-vehicle":id},$("cars"));element("path",{d:"M0 0",stroke:colors[id],"stroke-width":1,opacity:.6},group);element("rect",{x:-13,y:-16,width:26,height:30,rx:8,fill:"white",stroke:colors[id],"stroke-width":2},group);element("path",{d:"M-6 -8 Q-6 -11 -3 -11 H3 Q6 -11 6 -8 V3 H-6 Z M-6 -3 H6 M-4 7 V9 M4 7 V9 M-3 2 H-2 M2 2 H3",fill:"none",stroke:colors[id],"stroke-width":1.7,"stroke-linecap":"round"},group);const label=element("text",{y:24},group);label.textContent=id;carElements.set(id,group);
  }
  for(const select of [$("pickup"),$("dropoff")])for(const stop of data.stops){const option=document.createElement("option");option.value=stop.id;option.textContent=stop.name;select.append(option);}
  $("pickup").value=data.stops.some(s=>s.id===previousPickup)?previousPickup:"main_gate";$("dropoff").value=data.stops.some(s=>s.id===previousDropoff)?previousDropoff:"hitech";layoutStops();applyCrowd(crowd);
}
// Time-of-day prior only (not observed people); PC/web operator view, never the mobile client.
function applyCrowd(next){
  if(next&&mapData&&next.geometry_hash&&mapData.geometry_hash&&next.geometry_hash!==mapData.geometry_hash)return;
  crowd=next;const levels=new Map((crowdVisible&&next?next.roads:[]).map(r=>[r.road_id,r]));
  const zones=new Map((next?.zones||[]).map(z=>[z.id,z]));
  for(const [id,line] of roadElements){const road=levels.get(id);line.classList.toggle("crowd-caution",road?.level==="CAUTION");line.classList.toggle("crowd-avoid",road?.level==="AVOID");
    let title=line.querySelector("title");if(!road){title?.remove();continue;}if(!title)title=element("title",{},line);
    title.textContent=`${crowdNames[road.level]} · ${zones.get(road.zone_id)?.name||road.zone_id} · 예상 ${road.rho_prior.toFixed(2)}명/m²${road.reason==="CONGESTION_WINDOW"?" · 혼잡 시간대 선제 회피":""} (시간대 prior, 실측 아님)`;}
  const status=$("crowd-status");if(!status)return;
  if(!next){status.textContent="혼잡 예상 정보 없음";return;}
  $("crowd-reset-time").hidden=!next.time_override;
  const count=next.roads.length;status.textContent=`${next.time_override?"혼잡 시각 ":""}${next.time_of_day.slice(0,5)} 예상 ${next.in_congestion_window?"혼잡 시간대":"평시"} · ${count?`${count}개 구간`:"혼잡 구간 없음"}${crowdVisible?"":" (숨김)"}`;
}
async function changeCrowdTime(body){try{if(!crowdVisible){crowdVisible=true;$("toggle-crowd").setAttribute("aria-pressed",true);$("crowd-legend").hidden=false;}const next=await api("crowd/time",body);applyCrowd(next);toast(next.time_override?`혼잡 예상 시각 ${next.time_of_day.slice(0,5)} · 운행 시계는 그대로입니다`:"혼잡 예상 시각을 기본으로 되돌렸습니다");}catch(error){toast(error.message);}}
async function pollCrowd(){if(crowdPolling)return;crowdPolling=true;try{applyCrowd(await api("crowd"));}catch{}finally{crowdPolling=false;}}
function layoutStops(){
  const svg=$("map"),matrix=svg.getScreenCTM();if(!matrix)return;
  const scale=1/matrix.a,boxes=[];
  for(const group of $("stops").children){
    const x=Number(group.dataset.x),y=Number(group.dataset.y);group.setAttribute("transform",`translate(${x},${y}) scale(${scale})`);
    const text=group.querySelector("text"),position=new DOMPoint(x,y).matrixTransform(matrix),width=text.textContent.length*10+5;
    let dx=position.x+width+12>svg.getBoundingClientRect().right?-width-8:8,dy=group.dataset.stop==="main_gate"?38:-7;
    for(let tries=0;tries<12;tries++){const box={x:position.x+dx,y:position.y+dy-11,w:width,h:13};if(!boxes.some(b=>box.x<b.x+b.w&&box.x+box.w>b.x&&box.y<b.y+b.h&&box.y+box.h>b.y)){boxes.push(box);break;}dy-=13;}
    text.setAttribute("x",dx);text.setAttribute("y",dy);
  }
  for(const group of $("hubs").children){const x=Number(group.dataset.x),y=Number(group.dataset.y);group.setAttribute("transform",`translate(${x},${y}) scale(${scale})`);const text=group.querySelector("text"),position=new DOMPoint(x,y).matrixTransform(matrix),width=text.textContent.length*10;text.setAttribute("x",position.x+width+12>svg.getBoundingClientRect().right?-width-8:9);}
}
new ResizeObserver(()=>{layoutStops();renderFrame();}).observe($("map-container"));
$("pickup").addEventListener("focus",()=>stopTarget="pickup");$("dropoff").addEventListener("focus",()=>stopTarget="dropoff");
function drawRoutes(){
  $("routes").replaceChildren();if(!state)return;
  for(const vehicle of state.vehicles){
    if(selectedVehicle&&selectedVehicle!==vehicle.id)continue;
    for(const route of vehicle.routes)element("polyline",{points:pointString(route.points),stroke:colors[vehicle.id],"stroke-dasharray":route.phase==="RETURNING"?"7 5":"none",opacity:route.phase===vehicle.phase?1:.4},$("routes"));
  }
}
function applyState(next){
  if(state&&next.run_id===state.run_id&&next.time_s<state.time_s)return;
  state=next;receivedAt=performance.now();
  $("driving-count").textContent=next.vehicles.filter(v=>!["READY","CHARGING"].includes(v.phase)).length;
  $("queue-count").textContent=next.queue.length;$("queue-badge").textContent=next.queue.length;
  $("completed-count").textContent=next.completed;$("charging-count").textContent=next.vehicles.filter(v=>v.phase==="CHARGING").length;
  $("play").innerHTML=icon(next.paused?"play":"pause")+`<span>${next.paused?"시작":"일시정지"}</span>`;$("speed").value=String(next.speed);
  $("dispatch").value=next.dispatch||"greedy";$("dispatch-badge").textContent=`${policyNames[next.dispatch]||"Greedy"} 배차`;
  $("planner").value=next.planner||"dijkstra";$("crowd-routing").value=next.crowd_routing===false?"off":"on";
  $("fifo-label").textContent=next.dispatch==="fifo"?`가용 FIFO ${next.vehicle_fifo.join(" → ")||"복귀 충전 대기"}`:`${policyNames[next.dispatch]} 비용 기반 배차`;
  const fleetKey=JSON.stringify(next.vehicles.map(v=>[v.id,crowdRouteText(v),v.phase,v.physical_status,v.motion_source,v.cruise_speed_kmh,v.measured_speed_kmh==null?null:Math.round(v.measured_speed_kmh),v.obstacles_ignored,v.destination,v.home_name,Math.floor(v.soc*1000),Math.ceil(v.remaining_s)]));
  if(fleetKey!==lastFleetKey){lastFleetKey=fleetKey;$("fleet").innerHTML=next.vehicles.map(v=>`<button class="vehicle-card ${v.id===selectedVehicle?"selected":""}" data-id="${v.id}" style="--vehicle-color:${colors[v.id]}" aria-pressed="${v.id===selectedVehicle}"><div class="vehicle-top"><span class="vehicle-name"><i class="vehicle-symbol">${icon("bus")}</i>${v.id}</span><span class="phase phase-${v.phase.toLowerCase()}">${icon(v.phase==="CHARGING"?"bolt":v.phase==="READY"?"clock":"route")}${(v.motion_source==="unity_physics"?({PARKED:"Unity 대기",DRIVING:"Unity 자동 운행",MANEUVER:"Unity 저속 회차",YIELDING:"Unity 안전 대기",OFF_ROUTE:"Unity 경로 이탈",ARRIVED:"Unity 도착",STOPPED:"Unity 운행 중지",DISCONNECTED:"Unity 연결 끊김"}[v.physical_status]||"Unity 연결 대기"):phaseNames[v.phase])}</span></div><div class="vehicle-destination">${v.motion_source==="unity_physics"?(v.destination?`${esc(nameOf(v.destination))} · 자동 경로`:"PC에서 목적 거점 선택"):v.phase==="CHARGING"?`${esc(v.home_name)}   ${(next.battery_policy.charging_power_w/1000).toLocaleString()}kW 가상 고속 충전`:v.destination?`${esc(nameOf(v.destination))} ${v.phase==="RETURNING"?`→ ${esc(v.home_name)} 복귀`:"방면"}`:`${esc(v.home_name)}   다음 요청 대기`}${crowdRouteText(v)?` <small class="crowd-route">${esc(crowdRouteText(v))}</small>`:""}</div><div class="battery-row"><span class="battery-label">${icon("battery")} ${v.motion_source==="unity_physics"?"가상 배터리":"배터리"}</span><strong>${(v.soc*100).toFixed(1)}%</strong></div><div class="battery-track"><div class="battery-fill" style="width:${Math.max(0,Math.min(100,v.soc*100))}%"></div></div><div class="vehicle-bottom"><span>${Math.round(v.remaining_wh).toLocaleString()} / 2,000 Wh</span><span>${v.motion_source==="unity_physics"?(v.measured_speed_kmh==null?"속도 수신 대기":`${v.measured_speed_kmh.toFixed(0)} km/h · 설정 ${v.cruise_speed_kmh.toFixed(0)}`):v.phase==="READY"?"배차 대기":`${v.phase==="CHARGING"?"충전":"복귀"} ${duration(v.remaining_s)}`}</span></div></button>`).join("");}
  const queueKey=JSON.stringify(next.queue.map(r=>[r.id,next.waiting_reasons[r.id]]));
  if(queueKey!==lastQueueKey||!$("queue").children.length){lastQueueKey=queueKey;$("queue").innerHTML=next.queue.length?next.queue.map((r,i)=>`<div class="queue-item"><span class="queue-order">${String(i+1).padStart(2,"0")}</span><div><strong>${esc(nameOf(r.pickup_landmark_id))} → ${esc(nameOf(r.dropoff_landmark_id))}</strong><small>${esc(reasons[next.waiting_reasons[r.id]]||"가용 차량 대기")}</small></div><button class="cancel-button" data-cancel="${esc(r.id)}">취소</button></div>`).join(""):`<div class="empty">${icon("queue")}<strong>대기 요청이 없습니다</strong></div>`;}
  $("events").innerHTML=next.events.length?next.events.map(e=>`<div class="event"><time>${clockText(e.time_s)}</time><span>${esc(e.text.replaceAll(" ", " "))}</span></div>`).join(""):`<div class="empty">${icon("route")}<strong>운행 기록이 없습니다</strong></div>`;
  if($("fleet-dialog").open)renderFleetDetails();
  drawRoutes();renderFrame();
}
function pathPosition(vehicle,now){
  if(vehicle.motion_source==="unity_physics")return vehicle.position;
  if(vehicle.departed_at_s===null||!vehicle.trajectory.length)return vehicle.position;
  let elapsed=Math.max(0,now-vehicle.departed_at_s);
  for(const segment of vehicle.trajectory){
    if(elapsed<segment.duration_s){
      const lengths=segment.points.slice(1).map((p,i)=>Math.hypot(p[0]-segment.points[i][0],p[1]-segment.points[i][1]));
      let distance=lengths.reduce((a,b)=>a+b,0)*elapsed/segment.duration_s;
      for(let i=0;i<lengths.length;i++){if(distance<=lengths[i]&&lengths[i]>0){const a=segment.points[i],b=segment.points[i+1],f=distance/lengths[i];return[a[0]+(b[0]-a[0])*f,a[1]+(b[1]-a[1])*f];}distance-=lengths[i];}
      return segment.points.at(-1);
    }elapsed-=segment.duration_s;
  }return vehicle.trajectory.at(-1).points.at(-1);
}
function renderFrame(){if(!state)return;const elapsed=state.paused?0:Math.min(.35,(performance.now()-receivedAt)/1000)*state.speed,now=state.time_s+elapsed;$("clock").textContent=clockText(now);const scale=1/$("map").getScreenCTM().a,positions=state.vehicles.map(v=>pathPosition(v,now));for(let i=0;i<state.vehicles.length;i++){const v=state.vehicles[i],[x,y]=positions[i],group=carElements.get(v.id);if(!group)continue;const peers=positions.map((p,j)=>Math.hypot(p[0]-x,p[1]-y)<3?j:-1).filter(j=>j>=0),rank=peers.indexOf(i),dx=peers.length>1?(rank-(peers.length-1)/2)*40:0,dy=peers.length>1?-22:0;group.classList.toggle("selected",selectedVehicle===v.id);group.classList.add("vehicle-marker");group.setAttribute("transform",`translate(${x+dx*scale},${-y+dy*scale}) scale(${scale})`);group.querySelector("path").setAttribute("d",`M0 0 L${-dx} ${-dy}`);}}
function animate(){renderFrame();requestAnimationFrame(animate);}
$("play").addEventListener("click",()=>mutate("control",{paused:!state?.paused}).catch(()=>{}));
$("speed").addEventListener("change",event=>mutate("control",{speed:Number(event.target.value)}).catch(()=>{}));
$("reset").addEventListener("click",()=>$("reset-dialog").showModal());
$("reset-dialog").addEventListener("close",async()=>{if($("reset-dialog").returnValue==="reset"){const result=await mutate("reset",{}).catch(()=>null);if(result)toast("요청 차량 배터리를 초기화했습니다");}});
$("scenario-extensions").addEventListener("click",()=>mutate("scenario",{name:"extensions"}).then(result=>{if(result)toast("5개 목적지 요청 접수   10배속 시작");}).catch(()=>{}));
$("scenario-battery").addEventListener("click",()=>mutate("scenario",{name:"battery"}).then(result=>{if(result)toast("하이테크 18건 접수   100배속 시작");}).catch(()=>{}));
$("swap").addEventListener("click",()=>{const value=$("pickup").value;$("pickup").value=$("dropoff").value;$("dropoff").value=value;});
$("service-type").addEventListener("change",()=>{const cargo=$("service-type").value==="CARGO";$("load-label").textContent=cargo?"중량 (kg)":"인원 (명)";$("load").max=cargo?"20":"4";$("load").value="1";$("load").step=cargo?"0.1":"1";});
$("request-form").addEventListener("submit",async event=>{event.preventDefault();const cargo=$("service-type").value==="CARGO",load=Number($("load").value),message=$("form-message");message.classList.remove("error");if($("pickup").value===$("dropoff").value){message.textContent="출발과 도착 거점을 다르게 선택하세요.";message.classList.add("error");return;}try{const ack=await mutate("requests",{command_id:crypto.randomUUID(),owner_id:"web-demo",service_type:cargo?"CARGO":"PASSENGER",pickup_landmark_id:$("pickup").value,dropoff_landmark_id:$("dropoff").value,party_size:cargo?0:load,cargo_kg:cargo?load:0});if(!ack)return;message.textContent=ack.request.vehicle_id?`${ack.request.vehicle_id} 배차 완료${state.paused?"   시작 버튼을 눌러 운행하세요":""}`:`요청 접수 완료 ${policyNames[state.dispatch]} 대기 중`;toast(message.textContent);}catch(error){message.textContent=error.message;message.classList.add("error");}});
$("dispatch").addEventListener("change",event=>mutate("control",{dispatch:event.target.value}).then(result=>{if(result)toast("이후 배차부터 선택한 정책을 적용합니다");}).catch(()=>{}));
$("crowd-routing").addEventListener("change",event=>mutate("control",{crowd_routing:event.target.value==="on"}).then(result=>{if(result)toast(result.crowd_routing?"이후 경로 탐색에 혼잡 예상을 반영합니다 (실측 아님)":"이후 경로 탐색에서 혼잡 예상을 제외합니다");}).catch(()=>{}));
$("planner").addEventListener("change",event=>mutate("control",{planner:event.target.value}).then(result=>{if(result)toast("이후 배차부터 선택한 탐색을 적용합니다");}).catch(()=>{}));
$("toggle-nodes").addEventListener("click",()=>{const layer=$("graph-nodes"),visible=layer.hasAttribute("hidden");layer.toggleAttribute("hidden",!visible);$("toggle-nodes").setAttribute("aria-pressed",visible);$("toggle-nodes").textContent=visible?`노드 숨기기 (${mapData.nodes.length})`:"노드 보기";});
function clearPlanning(){planningTicket++;$("search-nodes").replaceChildren();$("planning-result").hidden=true;}
for(const id of ["pickup","dropoff"])$(id).addEventListener("change",clearPlanning);
$("swap").addEventListener("click",clearPlanning);
$("compare-path").addEventListener("click",async()=>{const ticket=++planningTicket,button=$("compare-path");button.disabled=true;try{const result=await api("planning",{pickup:$("pickup").value,dropoff:$("dropoff").value});if(ticket!==planningTicket)return;$("search-nodes").replaceChildren();const a=result.results.astar,d=result.results.dijkstra,nodes=new Map(mapData.nodes.map(n=>[n.id,n.point]));for(const id of a.stats.expanded_node_ids){const p=nodes.get(id);if(p)element("circle",{cx:p[0],cy:-p[1],r:4},$("search-nodes"));}if(a.found)element("polyline",{points:pointString(a.points)},$("search-nodes"));$("planning-result").hidden=false;$("planning-result").textContent=a.found?`선택 구간 A* ${a.stats.expanded_nodes}개 / Dijkstra ${d.stats.expanded_nodes}개 탐색 | 비용 ${a.cost_s.toFixed(1)}초 / ${d.cost_s.toFixed(1)}초 | ${a.length_m.toFixed(0)}m | A* ${(a.stats.planning_time_s*1000).toFixed(2)}ms / Dijkstra ${(d.stats.planning_time_s*1000).toFixed(2)}ms${a.crowd&&crowdReasons[a.crowd.reason]?` | ${crowdReasons[a.crowd.reason]}`:""}` : "선택한 구간의 경로가 없습니다";}catch(error){toast(error.message);}finally{button.disabled=false;}});
$("fleet").addEventListener("click",event=>{const card=event.target.closest("[data-id]");if(!card)return;selectedVehicle=selectedVehicle===card.dataset.id?null:card.dataset.id;lastFleetKey="";for(const node of $("fleet").children){node.classList.toggle("selected",node.dataset.id===selectedVehicle);node.setAttribute("aria-pressed",node.dataset.id===selectedVehicle);}drawRoutes();});
$("queue").addEventListener("click",event=>{const button=event.target.closest("[data-cancel]");if(button)mutate(`requests/${encodeURIComponent(button.dataset.cancel)}/cancel`,{}).catch(()=>{});});
$("fit").addEventListener("click",()=>setView([...initialView]));$("zoom-in").addEventListener("click",()=>zoom(.8));$("zoom-out").addEventListener("click",()=>zoom(1.25));
$("map").addEventListener("wheel",event=>{event.preventDefault();const box=$("map").getBoundingClientRect();zoom(event.deltaY<0?.85:1.18,(event.clientX-box.left)/box.width,(event.clientY-box.top)/box.height);},{passive:false});
let drag=null;
$("map").addEventListener("pointerdown",event=>{if(event.target.closest("[data-stop]"))return;const matrix=$("map").getScreenCTM().inverse();const p=new DOMPoint(event.clientX,event.clientY).matrixTransform(matrix);drag={x:p.x,y:p.y,view:[...mapView],matrix};$("map").setPointerCapture(event.pointerId);});
$("map").addEventListener("pointermove",event=>{if(!drag)return;const p=new DOMPoint(event.clientX,event.clientY).matrixTransform(drag.matrix);setView([drag.view[0]-(p.x-drag.x),drag.view[1]-(p.y-drag.y),drag.view[2],drag.view[3]]);});
$("map").addEventListener("pointerup",()=>drag=null);$("map").addEventListener("pointercancel",()=>drag=null);
$("map").addEventListener("keydown",event=>{if(event.target!==$("map"))return;const [x,y,w,h]=mapView;if(event.key==="+"||event.key==="=")zoom(.8);else if(event.key==="-")zoom(1.25);else if(event.key==="ArrowLeft")setView([x-w*.1,y,w,h]);else if(event.key==="ArrowRight")setView([x+w*.1,y,w,h]);else if(event.key==="ArrowUp")setView([x,y-h*.1,w,h]);else if(event.key==="ArrowDown")setView([x,y+h*.1,w,h]);else return;event.preventDefault();});
$("crowd-next-peak").addEventListener("click",()=>changeCrowdTime({action:"next_peak"}));
$("crowd-reset-time").addEventListener("click",()=>changeCrowdTime({action:"reset"}));
$("toggle-crowd").addEventListener("click",()=>{crowdVisible=!crowdVisible;$("toggle-crowd").setAttribute("aria-pressed",crowdVisible);$("crowd-legend").hidden=!crowdVisible;applyCrowd(crowd);});
async function boot(){try{mapData=await api("map");drawMap(mapData);await poll();if(!timer){timer=setInterval(poll,200);pollCrowd();setInterval(pollCrowd,1000);}}catch(error){connected(false);toast("지도를 불러오지 못했습니다. 서버와 지도 묶음을 확인하세요.");setTimeout(boot,3000);}}
document.fonts.ready.then(()=>{layoutStops();renderFrame();});
boot();animate();

function renderFleetDetails(){if(!state)return;$("fleet-detail-content").innerHTML=state.vehicles.map(v=>`<article class="fleet-detail-row"><h3>${esc(v.id)} <small>${(v.motion_source==="unity_physics"?({PARKED:"Unity 대기",DRIVING:"Unity 자동 운행",MANEUVER:"Unity 저속 회차",YIELDING:"Unity 안전 대기",OFF_ROUTE:"Unity 경로 이탈",ARRIVED:"Unity 도착",STOPPED:"Unity 운행 중지",DISCONNECTED:"Unity 연결 끊김"}[v.physical_status]||"Unity 연결 대기"):phaseNames[v.phase])}</small></h3><p>복귀 거점 ${esc(v.home_name)}</p><p>배터리 ${(v.soc*100).toFixed(1)}% / ${Math.round(v.remaining_wh).toLocaleString()}Wh</p><p>${v.motion_source==="unity_physics"?(v.measured_speed_kmh==null?"실측 속도 수신 대기":`실측 ${v.measured_speed_kmh.toFixed(1)} km/h · 순항 설정 ${v.cruise_speed_kmh.toFixed(0)} km/h`):`${v.phase==="CHARGING"?"충전":"복귀"} 잔여 ${duration(v.remaining_s)}`}</p>${v.motion_source==="unity_physics"?`<p>${v.obstacles_ignored?"장애물 무시 시뮬레이션 · 곡선/도착 감속 유지":"센서 기반 감속 적용"}</p>`:""}<p>요청 ${esc(v.request_id||"없음")}</p></article>`).join("");}
$("fleet-details").addEventListener("click",()=>{renderFleetDetails();$("fleet-dialog").showModal();});
