<?php
declare(strict_types=1);
// Сравнение результатов по комплектующим: разбор полного результата (схема 1.0/1.1),
// медианы по одинаковым процессорам, видеокартам, памяти и накопителям,
// подробная страница результата и рейтинг по комплектующим.

const BENCH_GPU_REFS=['fp32'=>48.97,'int32'=>27.20,'memory'=>753.0,'mandelbrot'=>13881.0];
const BENCH_KEY_COLUMNS=['cpu'=>'cpu_key','gpu'=>'gpu_tested','memory'=>'mem_key','storage'=>'disk_model'];

function bench_num($v,float $min=0.0,float $max=1e12): ?float {
 if((!is_int($v)&&!is_float($v))||!is_finite((float)$v))return null;
 $v=(float)$v;return $v<$min||$v>$max?null:$v;
}
function bench_str($v,int $max=180): string {
 if(!is_string($v))return '';
 return mb_substr(trim(preg_replace('/[\x00-\x1f\x7f]/u','',$v)??''),0,$max);
}
/** «AMD Ryzen 7 7800X3D 8-Core Processor» → «AMD Ryzen 7 7800X3D». */
function bench_norm(string $name): string {
 $n=preg_replace(['/\((R|TM)\)/i','/[®™]/u','/\b\d+-Core Processor\b/i','/\bwith Radeon Graphics\b/i','/\s+/u'],['','','','',' '],$name)??$name;
 return trim($n);
}
/** Поля для сравнения из присланного JSON. Неизвестное или неверное — null. */
function bench_extract(array $p): array {
 $system=is_array($p['system']??null)?$p['system']:[];
 $results=is_array($p['results']??null)?$p['results']:[];
 $x=['cpu_key'=>bench_norm(bench_str($system['cpu']['name']??'')),'gpu_tested'=>'','gpu_score'=>null,'cpu_power'=>null,'gpu_power'=>null,
  'mem_key'=>'','mem_read'=>null,'mem_latency'=>null,'disk_model'=>'','disk_seq_read'=>null,'disk_seq_write'=>null,'disk_rnd_read'=>null,
  'power_source'=>'','idle_load'=>null];
 $x['cpu_power']=bench_num($results['cpu']['thermal']['max_power_w']??null,1,2000);
 // Балл видеокарты всегда пересчитывается сервером из сырых значений (эталон RTX 5070 Ti = 1000).
 $g=$results['gpu']??null;
 if(is_array($g)&&($p['methodology']['gpu']??null)==='gpu-1'){
  $scores=[];
  foreach(is_array($g['subtests']??null)?$g['subtests']:[] as $t){
   if(!is_array($t))continue;
   $id=$t['id']??null;$v=bench_num($t['value']??null,0.000001);
   if(is_string($id)&&isset(BENCH_GPU_REFS[$id])&&$v!==null)$scores[$id]=$v/BENCH_GPU_REFS[$id]*1000;
  }
  $name=bench_norm(bench_str($g['adapter']['name']??''));
  if(count($scores)===4&&$name!==''){
   $x['gpu_score']=exp(array_sum(array_map('log',$scores))/4);
   $x['gpu_tested']=$name;
   $x['gpu_power']=bench_num($g['thermal']['max_power_w']??null,1,2000);
  }
 }
 $m=$system['memory']??null;
 if(is_array($m)){
  $type=bench_str($m['type']??'',20);$speed=bench_num($m['speed_mts']??null,100,20000);$total=bench_num($m['total_gb']??null,0.5,100000);
  if($type!==''||$speed!==null){
   $x['mem_key']=($type!==''?$type:'RAM').($speed!==null?'-'.(int)round($speed):'');
   if($total!==null)$x['mem_key'].=' · '.rtrim(rtrim(number_format($total,1,'.',''),'0'),'.').' ГБ';
  }
 }
 // mem-1 (буфер 256 МБ) завышал чтение на Ryzen X3D из-за кэша L3: в сравнение идёт только mem-2.
 if(($p['methodology']['memory']??null)==='mem-2'){
  $x['mem_read']=bench_num($results['memory']['read_gbs']??null,0.1,5000);
  $x['mem_latency']=bench_num($results['memory']['latency_ns']??null,1,10000);
 }
 $st=$results['storage'][0]??null;
 if(is_array($st)){
  $ref=$st['disk_ref']??null;
  foreach(is_array($system['storage']??null)?$system['storage']:[] as $d)
   if(is_array($d)&&is_string($ref)&&($d['ref']??null)===$ref)$x['disk_model']=bench_str($d['model']??'');
  $modes=is_array($st['modes']??null)?$st['modes']:[];
  $x['disk_seq_read']=bench_num($modes['seq1m_q8t1']['read_mbs']??null,0.01,100000);
  $x['disk_seq_write']=bench_num($modes['seq1m_q8t1']['write_mbs']??null,0.01,100000);
  $x['disk_rnd_read']=bench_num($modes['rnd4k_q1t1']['read_mbs']??null,0.001,100000);
 }
 $ps=$p['run']['power_source']??null;$x['power_source']=in_array($ps,['ac','battery'],true)?$ps:'';
 $x['idle_load']=bench_num($p['run']['idle_cpu_load_pct']??null,0,100);
 return $x;
}
/** Полный результат для хранения: без идентификатора установки. */
function bench_payload_for_storage(array $p): string {
 unset($p['client']['install_id']);
 return json_encode($p,JSON_UNESCAPED_UNICODE|JSON_UNESCAPED_SLASHES|JSON_THROW_ON_ERROR);
}

// ---------- Медианы ----------

function bench_median(array $values): ?float {
 $v=[];foreach($values as $x)if($x!==null&&is_numeric($x))$v[]=(float)$x;
 $n=count($v);if(!$n)return null;sort($v);
 return $n%2?$v[intdiv($n,2)]:($v[$n/2-1]+$v[$n/2])/2;
}
function bench_percentile(?float $yours,array $values): ?float {
 if($yours===null)return null;
 $v=[];foreach($values as $x)if($x!==null&&is_numeric($x))$v[]=(float)$x;
 if(count($v)<5)return null;
 return round(count(array_filter($v,fn($x)=>$x<$yours))/count($v)*100);
}
/** Ноутбук от батареи и сильная фоновая нагрузка искажают сравнение. */
function bench_fair(): string {return " AND b.power_source<>'battery' AND (b.idle_load IS NULL OR b.idle_load<=15)";}
/** Последние допустимые результаты других установок с тем же компонентом. */
function bench_peers(string $kind,string $value,string $excludeInstall): array {
 $col=BENCH_KEY_COLUMNS[$kind]??null;if(!$col||$value==='')return [];
 $since=time()-365*86400;
 return rows('SELECT b.id,b.single_score,b.multi_score,b.gpu_score,b.cpu_power,b.gpu_power,b.mem_read,b.mem_latency,b.disk_seq_read,b.disk_seq_write,b.disk_rnd_read,b.payload'
  .bench_where()." AND b.methodology='cpu-1' AND b.$col=? AND b.install_hash<>?".bench_fair().' LIMIT 2000',[$since,$since,$value,$excludeInstall]);
}
/** Скорость шины: «PCIe 4.0 ×16» или «SATA III (6 Гбит/с)». */
function bench_link($l): ?string {
 if(!is_array($l))return null;
 $gen=fn($v)=>is_int($v)&&$v>=1&&$v<=6?$v:null;
 if(($l['interface']??'')==='sata'){
  $n=[1=>'SATA I (1,5 Гбит/с)',2=>'SATA II (3 Гбит/с)',3=>'SATA III (6 Гбит/с)'];$c=$gen($l['current_gen']??null);$m=$gen($l['max_gen']??null);
  if(!$c&&!$m)return null;$t=$n[$c?:$m]??'SATA';return $c&&$m&&$m>$c?$t.' (поддерживает '.$n[$m].')':$t;
 }
 if(($l['interface']??'')!=='pcie')return null;
 $c=$gen($l['current_gen']??null);$cw=bench_num($l['current_width']??null,1,32);$m=$gen($l['max_gen']??null);$mw=bench_num($l['max_width']??null,1,32);
 $f=fn($g,$w)=>'PCIe '.$g.'.0'.($w?' ×'.(int)$w:'');
 if(!$c&&!$m)return null;$now=$c?$f($c,$cw):$f($m,$mw);
 return $c&&$m&&($m!==$c||$mw!=$cw)?$now.' (поддерживает '.$f($m,$mw).')':$now;
}
function bench_payload(?string $json): ?array {
 if(!$json)return null;
 try{$p=json_decode($json,true,64,JSON_THROW_ON_ERROR);}catch(Throwable $e){return null;}
 return is_array($p)?$p:null;
}
function bench_gpu_value(?array $p,string $id): ?float {
 foreach(is_array($p['results']['gpu']['subtests']??null)?$p['results']['gpu']['subtests']:[] as $t)
  if(is_array($t)&&($t['id']??null)===$id)return bench_num($t['value']??null,0.000001);
 return null;
}
function bench_metric(string $key,$yours,array $others): array {
 $m=bench_median($others);
 return ['key'=>$key,'yours'=>$yours!==null&&is_numeric($yours)?round((float)$yours,2):null,'others'=>$m!==null?round($m,2):null];
}
/** Сравнение одного результата с другими: формат GET /api/bench/results/{id}/compare. */
function bench_compare(array $r): array {
 $mine=bench_payload($r['payload']??null);$out=[];
 if(($r['cpu_key']??'')!==''){
  $peers=bench_peers('cpu',$r['cpu_key'],$r['install_hash']);
  $out[]=['kind'=>'cpu','model'=>$r['cpu_key'],'samples'=>count($peers),
   'percentile'=>bench_percentile((float)$r['multi_score'],array_column($peers,'multi_score')),
   'metrics'=>[bench_metric('cpu.multi',$r['multi_score'],array_column($peers,'multi_score')),
    bench_metric('cpu.single',$r['single_score'],array_column($peers,'single_score')),
    bench_metric('cpu.max_power_w',$r['cpu_power'],array_column($peers,'cpu_power'))]];
 }
 if(($r['gpu_tested']??'')!==''){
  $peers=bench_peers('gpu',$r['gpu_tested'],$r['install_hash']);
  $fp32=[];$mem=[];foreach($peers as $peer){$pp=bench_payload($peer['payload']);$fp32[]=bench_gpu_value($pp,'fp32');$mem[]=bench_gpu_value($pp,'memory');}
  $out[]=['kind'=>'gpu','model'=>$r['gpu_tested'],'samples'=>count($peers),
   'percentile'=>bench_percentile($r['gpu_score']!==null?(float)$r['gpu_score']:null,array_column($peers,'gpu_score')),
   'metrics'=>[bench_metric('gpu.score',$r['gpu_score'],array_column($peers,'gpu_score')),
    bench_metric('gpu.fp32_tflops',bench_gpu_value($mine,'fp32'),$fp32),
    bench_metric('gpu.memory_gbs',bench_gpu_value($mine,'memory'),$mem),
    bench_metric('gpu.max_power_w',$r['gpu_power'],array_column($peers,'gpu_power'))]];
 }
 if(($r['mem_key']??'')!==''&&$r['mem_read']!==null){
  $peers=bench_peers('memory',$r['mem_key'],$r['install_hash']);
  $out[]=['kind'=>'memory','model'=>$r['mem_key'],'samples'=>count($peers),
   'percentile'=>bench_percentile((float)$r['mem_read'],array_column($peers,'mem_read')),
   'metrics'=>[bench_metric('memory.read_gbs',$r['mem_read'],array_column($peers,'mem_read')),
    bench_metric('memory.latency_ns',$r['mem_latency'],array_column($peers,'mem_latency'))]];
 }
 if(($r['disk_model']??'')!==''){
  $peers=bench_peers('storage',$r['disk_model'],$r['install_hash']);
  $out[]=['kind'=>'storage','model'=>$r['disk_model'],'samples'=>count($peers),
   'percentile'=>bench_percentile($r['disk_seq_read']!==null?(float)$r['disk_seq_read']:null,array_column($peers,'disk_seq_read')),
   'metrics'=>[bench_metric('storage.seq1m_q8t1_read_mbs',$r['disk_seq_read'],array_column($peers,'disk_seq_read')),
    bench_metric('storage.seq1m_q8t1_write_mbs',$r['disk_seq_write'],array_column($peers,'disk_seq_write')),
    bench_metric('storage.rnd4k_q1t1_read_mbs',$r['disk_rnd_read'],array_column($peers,'disk_rnd_read'))]];
 }
 return $out;
}
function bench_full_row(string $id): ?array {
 return one('SELECT '.bench_public_fields().',install_hash,payload FROM bench_results WHERE id=? AND status IN (?,?)',[$id,'accepted','pending_review']);
}
function bench_compare_api(string $id): never {
 testing_uuid($id);
 $r=bench_full_row($id);if(!$r)fail('Результат не найден.',404);
 out(['result_id'=>$r['id'],'components'=>bench_compare($r)]);
}

// ---------- Отображение ----------

function bench_fmt($v,int $dec=0): string {
 if($v===null||!is_numeric($v))return '—';
 $v=(float)$v;if($dec>0&&$v>=100)$dec=0;elseif($dec>1&&$v>=10)$dec=1;
 return number_format($v,$dec,',',' ');
}
const BENCH_METRICS=[
 'cpu.multi'=>['Все потоки','баллов',0,false],'cpu.single'=>['Один поток','баллов',0,false],'cpu.max_power_w'=>['Макс. мощность','Вт',0,null],
 'gpu.score'=>['Балл видеокарты','баллов',0,false],'gpu.fp32_tflops'=>['Вычисления FP32','TFLOPS',2,false],'gpu.memory_gbs'=>['Скорость видеопамяти','ГБ/с',0,false],'gpu.max_power_w'=>['Макс. мощность','Вт',0,null],
 'memory.read_gbs'=>['Чтение','ГБ/с',1,false],'memory.latency_ns'=>['Задержка','нс',1,true],
 'storage.seq1m_q8t1_read_mbs'=>['SEQ1M Q8T1 · чтение','МБ/с',0,false],'storage.seq1m_q8t1_write_mbs'=>['SEQ1M Q8T1 · запись','МБ/с',0,false],'storage.rnd4k_q1t1_read_mbs'=>['RND4K Q1T1 · чтение','МБ/с',2,false],
];
const BENCH_KINDS=['cpu'=>['Процессор','такой же процессор'],'gpu'=>['Видеокарта','такая же видеокарта'],'memory'=>['Оперативная память','такая же конфигурация памяти'],'storage'=>['Накопитель','такой же накопитель']];

/** Сравнение одного компонента: «этот результат | другие с таким же компонентом». */
function bench_render_compare(array $c): void {
 $e='testing_escape';[$kindName,$same]=BENCH_KINDS[$c['kind']];
 $main=$c['metrics'][0]??null;[$label,$unit,$dec]=BENCH_METRICS[$main['key']]??[$main['key'],'',0];
 $power=null;foreach($c['metrics'] as $m)if(str_ends_with($m['key'],'max_power_w'))$power=$m;
 $diff=$main&&$main['yours']!==null&&$main['others']?($main['yours']-$main['others'])/$main['others']*100:null;
 $lower=BENCH_METRICS[$main['key']][3]??false;
 $cls=$diff===null||abs($diff)<1?'':((($lower?-$diff:$diff)>0)?' good':' bad');
 ?><div class="bench-vs"><div><small>Этот результат</small><strong><?= $e(bench_fmt($main['yours'],$dec)) ?> <span><?= $e($unit) ?></span></strong><?php if($power&&$power['yours']!==null): ?><em><?= $e(bench_fmt($power['yours'])) ?> Вт</em><?php endif; ?></div><div><small><?= $c['samples']?'Другие · '.$e($same).' · '.(int)$c['samples']:'Другие · '.$e($same) ?></small><?php if($c['samples']&&$main['others']!==null): ?><strong><?= $e(bench_fmt($main['others'],$dec)) ?> <span><?= $e($unit) ?> · медиана</span></strong><?php if($power&&$power['others']!==null): ?><em><?= $e(bench_fmt($power['others'])) ?> Вт</em><?php endif; ?><?php else: ?><strong class="bench-none">Пока нет других результатов</strong><?php endif; ?></div><div class="bench-diff<?= $cls ?>"><?php if($diff!==null): ?><?= ($diff>=0?'+':'−').$e(number_format(abs($diff),1,',',' ')) ?> %<?php if($c['percentile']!==null): ?><small>быстрее <?= (int)$c['percentile'] ?> % таких же</small><?php endif; ?><?php else: ?>—<?php endif; ?></div></div><?php
 if(count($c['metrics'])>1){
  ?><table class="bench-table"><thead><tr><th>Показатель</th><th>Этот результат</th><th>Другие · медиана</th><th>Разница</th></tr></thead><tbody><?php
  foreach($c['metrics'] as $m){
   [$l,$u,$d,$lo]=BENCH_METRICS[$m['key']]??[$m['key'],'',0,null];
   $md=$m['yours']!==null&&$m['others']?($m['yours']-$m['others'])/$m['others']*100:null;
   $mc=$md===null||abs($md)<1||$lo===null?'':((($lo?-$md:$md)>0)?' class="good"':' class="bad"');
   ?><tr><td><?= $e($l) ?></td><td class="testing-points"><?= $e(bench_fmt($m['yours'],$d).' '.$u) ?></td><td><?= $e(bench_fmt($m['others'],$d).($m['others']!==null?' '.$u:'')) ?></td><td<?= $mc ?>><?= $md===null?'—':$e(($md>=0?'+':'−').number_format(abs($md),1,',',' ').' %') ?></td></tr><?php
  }
  ?></tbody></table><?php
 }
}
function bench_rows_table(array $headers,array $rows): void {
 $e='testing_escape';
 ?><table class="bench-table"><thead><tr><?php foreach($headers as $h): ?><th><?= $e($h) ?></th><?php endforeach; ?></tr></thead><tbody><?php foreach($rows as $row): ?><tr><?php foreach($row as $i=>$cell): ?><td<?= $i?' class="testing-points"':'' ?>><?= $e($cell) ?></td><?php endforeach; ?></tr><?php endforeach; ?></tbody></table><?php
}
function bench_specs(array $items): void {
 $e='testing_escape';
 ?><dl class="bench-specs"><?php foreach($items as $label=>$value): if($value===null||$value==='')continue; ?><div><dt><?= $e($label) ?></dt><dd><?= $e($value) ?></dd></div><?php endforeach; ?></dl><?php
}
function bench_part_open(string $kind,string $model): void {
 $e='testing_escape';[$kindName]=BENCH_KINDS[$kind];
 $q=http_build_query(['view'=>'systems','q'=>$model]);
 ?><section class="bench-part"><header><span><?= $e($kindName) ?></span><h2><?= $e($model) ?></h2><a href="/important/system-rating?<?= $e($q) ?>">Все результаты с этим компонентом</a></header><?php
}

/** Подробная страница результата /bench/{id}. */
function bench_result_page(array $r,string $path): never {
 $e='testing_escape';$p=bench_payload($r['payload']??null);
 $compare=[];foreach(bench_compare($r) as $c)$compare[$c['kind']]=$c;
 testing_header('Результат тестирования',$path);
 $sys=is_array($p['system']??null)?$p['system']:[];$res=is_array($p['results']??null)?$p['results']:[];$run=is_array($p['run']??null)?$p['run']:[];
 ?><p class="testing-overline">PROLOOT TESTER</p><h1>Результат тестирования<span>.</span></h1><p class="testing-lead"><?= $e(implode(' · ',array_filter([$r['cpu_key']?:$r['cpu_name'],$r['gpu_tested'],$r['mem_key']]))) ?></p>
 <div class="bench-cards"><?php
 $cards=['CPU · все потоки'=>[$r['multi_score'],'баллов',0],'CPU · один поток'=>[$r['single_score'],'баллов',0],'Видеокарта'=>[$r['gpu_score'],'баллов',0],'Память · чтение'=>[$r['mem_read'],'ГБ/с',1],'Накопитель · чтение'=>[$r['disk_seq_read'],'МБ/с',0]];
 foreach($cards as $label=>[$v,$u,$d]): if($v===null)continue; ?><article><span><?= $e($label) ?></span><strong><?= $e(bench_fmt($v,$d)) ?></strong><small><?= $e($u) ?></small></article><?php endforeach; ?></div><?php
 if($r['status']==='pending_review'): ?><p class="testing-note">Результат ожидает проверки и пока не участвует в рейтинге.</p><?php endif;

 // Процессор
 $cpu=is_array($res['cpu']??null)?$res['cpu']:[];
 bench_part_open('cpu',$r['cpu_key']?:$r['cpu_name']);
 if(isset($compare['cpu']))bench_render_compare($compare['cpu']);
 $names=['integer'=>'Целочисленные вычисления','float'=>'Плавающая точка','simd'=>'Векторные (SIMD/AVX)','sort'=>'Сортировка данных'];
 $rows=[];foreach(is_array($cpu['subtests']??null)?$cpu['subtests']:[] as $t)if(is_array($t))$rows[]=[$names[$t['id']??'']??(string)($t['id']??''),bench_fmt($t['single']??null),bench_fmt($t['multi']??null)];
 if($rows)bench_rows_table(['Подтест','1 поток','Все потоки'],$rows);
 $c=is_array($sys['cpu']??null)?$sys['cpu']:[];$th=is_array($cpu['thermal']??null)?$cpu['thermal']:[];
 bench_specs(['Ядра / потоки'=>isset($c['cores'])?bench_fmt($c['cores']).' / '.bench_fmt($c['threads']??null):null,'Базовая частота'=>isset($c['base_clock_mhz'])?bench_fmt($c['base_clock_mhz']).' МГц':null,
  'Кэш L2 / L3'=>isset($c['l2_kb'])?bench_fmt(($c['l2_kb']??0)/1024).' / '.bench_fmt(($c['l3_kb']??0)/1024).' МБ':null,
  'Макс. частота во время теста'=>isset($th['max_clock_mhz'])?bench_fmt($th['max_clock_mhz']).' МГц':null,'Макс. температура'=>isset($th['max_temp_c'])?bench_fmt($th['max_temp_c']).' °C':null,
  'Макс. мощность'=>isset($th['max_power_w'])?bench_fmt($th['max_power_w']).' Вт':null,'Потоков в тесте'=>isset($cpu['threads_used'])?bench_fmt($cpu['threads_used']):null]);
 ?></section><?php

 // Видеокарта
 $gpu=is_array($res['gpu']??null)?$res['gpu']:null;
 if($gpu&&$r['gpu_tested']){
  bench_part_open('gpu',$r['gpu_tested']);
  if(isset($compare['gpu']))bench_render_compare($compare['gpu']);
  $gn=['fp32'=>'Вычисления FP32','int32'=>'Целочисленные INT32','memory'=>'Скорость видеопамяти','mandelbrot'=>'Тяжёлый шейдер'];
  $rows=[];foreach(is_array($gpu['subtests']??null)?$gpu['subtests']:[] as $t){if(!is_array($t))continue;$id=$t['id']??'';$v=bench_num($t['value']??null,0.000001);
   $rows[]=[$gn[$id]??(string)$id,bench_fmt($v,2).' '.bench_str($t['unit']??'',20),isset(BENCH_GPU_REFS[$id])&&$v!==null?bench_fmt($v/BENCH_GPU_REFS[$id]*1000):'—'];}
  if($rows)bench_rows_table(['Подтест','Результат','Баллов'],$rows);
  $th=is_array($gpu['thermal']??null)?$gpu['thermal']:[];$vt=is_array($gpu['vram_test']??null)?$gpu['vram_test']:null;
  $gpuSys=null;foreach(is_array($sys['gpus']??null)?$sys['gpus']:[] as $gg)if(is_array($gg)&&bench_norm(bench_str($gg['name']??''))===$r['gpu_tested'])$gpuSys=$gg;
  $pcieLoad=bench_link($gpu['adapter']['pcie_under_load']??null);$pcieMax=is_array($gpuSys['pcie']??null)?$gpuSys['pcie']:null;
  bench_specs(['Шина'=>$pcieLoad?$pcieLoad.' (под нагрузкой)':($pcieMax&&isset($pcieMax['max_gen'])?'PCIe '.(int)$pcieMax['max_gen'].'.0 ×'.(int)($pcieMax['max_width']??0).' (максимум устройства)':null),
   'Видеопамять'=>isset($gpu['adapter']['vram_mb'])?bench_fmt($gpu['adapter']['vram_mb']).' МБ':null,'Макс. температура'=>isset($th['max_temp_c'])?bench_fmt($th['max_temp_c']).' °C':null,
   'Макс. мощность'=>isset($th['max_power_w'])?bench_fmt($th['max_power_w']).' Вт':null,'Макс. частота ядра'=>isset($th['max_core_clock_mhz'])?bench_fmt($th['max_core_clock_mhz']).' МГц':null,
   'Проверка видеопамяти'=>$vt?(($vt['passed']??false)===true?'Ошибок нет':'Ошибок: '.bench_fmt($vt['errors']??null)).' · '.bench_fmt($vt['tested_mb']??null).' МБ':null]);
  ?></section><?php
 }

 // Память
 $mem=is_array($sys['memory']??null)?$sys['memory']:[];$mr=is_array($res['memory']??null)?$res['memory']:null;
 if($r['mem_key']||$mr){
  bench_part_open('memory',$r['mem_key']?:'Оперативная память');
  if(isset($compare['memory']))bench_render_compare($compare['memory']);
  if($mr)bench_rows_table(['Показатель','Результат'],[['Чтение',bench_fmt($mr['read_gbs']??null,1).' ГБ/с'],['Запись',bench_fmt($mr['write_gbs']??null,1).' ГБ/с'],['Копирование',bench_fmt($mr['copy_gbs']??null,1).' ГБ/с'],['Задержка',bench_fmt($mr['latency_ns']??null,1).' нс']]);
  $mods=[];foreach(is_array($mem['modules']??null)?$mem['modules']:[] as $mod)if(is_array($mod))$mods[]=trim(bench_fmt($mod['capacity_gb']??null).' ГБ '.bench_str($mod['manufacturer']??'',40).' '.bench_str($mod['part_number']??'',60));
  bench_specs(['Модули'=>$mods?implode('; ',$mods):null]);
  ?></section><?php
 }

 // Накопитель
 $st=is_array($res['storage'][0]??null)?$res['storage'][0]:null;
 if($r['disk_model']&&$st){
  bench_part_open('storage',$r['disk_model']);
  if(isset($compare['storage']))bench_render_compare($compare['storage']);
  $rows=[];foreach(['seq1m_q8t1'=>'SEQ1M Q8T1','seq1m_q1t1'=>'SEQ1M Q1T1','rnd4k_q32t1'=>'RND4K Q32T1','rnd4k_q1t1'=>'RND4K Q1T1','rnd4k_q32t16'=>'RND4K Q32T16'] as $k=>$label){
   $mode=$st['modes'][$k]??null;if(!is_array($mode))continue;$rows[]=[$label,bench_fmt($mode['read_mbs']??null,2).' МБ/с',bench_fmt($mode['write_mbs']??null,2).' МБ/с'];}
  if($rows)bench_rows_table(['Режим','Чтение','Запись'],$rows);
  $disk=null;foreach(is_array($sys['storage']??null)?$sys['storage']:[] as $d)if(is_array($d)&&($d['ref']??null)===($st['disk_ref']??''))$disk=$d;
  $h=is_array($disk['health']??null)?$disk['health']:[];
  bench_specs(['Тип'=>trim(bench_str($disk['type']??'',10).' '.bench_str($disk['bus']??'',20))?:null,'Интерфейс'=>bench_link($disk['link']??null),'Объём'=>isset($disk['capacity_gb'])?bench_fmt($disk['capacity_gb']).' ГБ':null,
   'Остаток ресурса'=>isset($h['life_left_pct'])?bench_fmt($h['life_left_pct']).' %':null,'Записано за всё время'=>isset($h['written_tb'])?bench_fmt($h['written_tb'],2).' ТБ':null,
   'Наработка'=>isset($h['power_on_hours'])?bench_fmt($h['power_on_hours']).' ч':null]);
  ?></section><?php
 }

 // Система и условия прогона
 $gpus=[];foreach(is_array($sys['gpus']??null)?$sys['gpus']:[] as $g)if(is_array($g))$gpus[]=bench_str($g['name']??'').(isset($g['vram_mb'])?' ('.bench_fmt($g['vram_mb']).' МБ)':'');
 $disks=[];foreach(is_array($sys['storage']??null)?$sys['storage']:[] as $d)if(is_array($d))$disks[]=bench_str($d['model']??'').(($lk=bench_link($d['link']??null))?' ('.$lk.')':'');
 $bios=is_array($sys['bios']??null)?$sys['bios']:[];
 $power=['ac'=>'От сети','battery'=>'От батареи'][$run['power_source']??'']??null;
 ?><section class="bench-part"><header><span>Система</span><h2>Конфигурация и условия теста</h2></header><?php
 bench_specs(['Операционная система'=>trim($r['os_name'].' '.$r['os_version']),'Тип устройства'=>['desktop'=>'Настольный ПК','laptop'=>'Ноутбук'][$r['form_factor']]??null,
  'Материнская плата'=>bench_str($sys['device']['motherboard']??'')?:null,'BIOS'=>trim(bench_str($bios['vendor']??'',60).' '.bench_str($bios['version']??'',60).' '.bench_str($bios['date']??'',20))?:null,
  'Видеокарты'=>$gpus?implode('; ',$gpus):($r['gpu_name']?:null),'Оперативная память'=>$r['memory_gb']!==null?bench_fmt($r['memory_gb']).' ГБ':null,'Накопители'=>$disks?implode('; ',$disks):null,
  'Питание'=>$power,'Схема электропитания'=>bench_str($run['power_plan']??'',80)?:null,'Фоновая загрузка CPU перед тестом'=>isset($run['idle_cpu_load_pct'])?bench_fmt($run['idle_cpu_load_pct'],1).' %':null,
  'Защита VBS'=>isset($sys['security']['vbs'])&&is_bool($sys['security']['vbs'])?($sys['security']['vbs']?'Включена':'Выключена'):null,
  'Длительность прогона'=>isset($run['duration_s'])?bench_fmt($run['duration_s']).' с':null,'Методика'=>implode(', ',array_filter([$r['methodology'],$r['gpu_tested']?'gpu-1':null,$st?'disk-1':null,$mr?($p['methodology']['memory']??'mem-1'):null])),
  'Приложение'=>$r['app_version'],'Дата'=>gmdate('d.m.Y H:i',(int)$r['created_at']+10800).' МСК']);
 ?></section><?php
 if(!$p): ?><p class="testing-note">Этот результат прислан до хранения полных данных, поэтому подробности недоступны. Отправьте новый прогон из программы, чтобы увидеть все комплектующие.</p><?php endif; ?>
 <p class="testing-note">Сравнение — медиана последних результатов других пользователей с таким же компонентом за год (без ноутбуков на батарее и прогонов с фоновой нагрузкой выше 15 %). Результат прислан приложением; выполнение теста независимо не подтверждено.</p><a class="testing-button" href="/important/system-rating">Открыть рейтинг систем</a><?php
 testing_footer();
}

/** Рейтинг по комплектующим: медианы по моделям. */
function bench_component_table(string $view,string $where,array $args): void {
 $e='testing_escape';$col=BENCH_KEY_COLUMNS[$view]??null;if(!$col)return;
 $items=rows('SELECT b.'.$col.' k,b.single_score,b.multi_score,b.gpu_score,b.cpu_power,b.gpu_power,b.mem_read,b.mem_latency,b.disk_seq_read,b.disk_seq_write,b.disk_rnd_read'
  .($view==='gpu'?',b.payload':'').$where." AND b.$col<>''".bench_fair(),$args);
 $groups=[];foreach($items as $it)$groups[$it['k']][]=$it;
 $defs=[
  'cpu'=>[['Медиана · все потоки','multi_score',0,''],['Медиана · один поток','single_score',0,''],['Медиана мощности','cpu_power',0,' Вт']],
  'gpu'=>[['Медиана баллов','gpu_score',0,''],['Медиана FP32','fp32',2,' TFLOPS'],['Медиана мощности','gpu_power',0,' Вт']],
  'memory'=>[['Медиана чтения','mem_read',1,' ГБ/с'],['Медиана задержки','mem_latency',1,' нс']],
  'storage'=>[['SEQ1M Q8T1 · чтение','disk_seq_read',0,' МБ/с'],['SEQ1M Q8T1 · запись','disk_seq_write',0,' МБ/с'],['RND4K Q1T1 · чтение','disk_rnd_read',2,' МБ/с']],
 ][$view];
 $table=[];
 foreach($groups as $key=>$list){
  if($view==='gpu')foreach($list as &$it){$it['fp32']=bench_gpu_value(bench_payload($it['payload']),'fp32');}unset($it);
  $row=['key'=>(string)$key,'samples'=>count($list),'values'=>[]];
  foreach($defs as [$label,$field,$dec,$unit])$row['values'][]=bench_median(array_column($list,$field));
  $row['best']=max(array_map(fn($x)=>(float)($x[$defs[0][1]]??0),$list));
  $table[]=$row;
 }
 usort($table,fn($a,$b)=>($b['values'][0]??0)<=>($a['values'][0]??0));
 if(!$table){?><section class="testing-empty"><span class="testing-icon" aria-hidden="true">▥</span><h2>Пока нет данных</h2><p>Результаты с этими комплектующими появятся после отправки прогонов из ProLoot Tester 0.8 и новее.</p></section><?php return;}
 $names=['cpu'=>'Процессор','gpu'=>'Видеокарта','memory'=>'Конфигурация памяти','storage'=>'Накопитель'];
 ?><div class="testing-table-scroll"><table class="testing-table"><thead><tr><th>Место</th><th><?= $names[$view] ?></th><th>Результатов</th><?php foreach($defs as [$label]): ?><th><?= $e($label) ?></th><?php endforeach; ?><th>Лучший</th></tr></thead><tbody><?php foreach($table as $i=>$row): ?><tr><td class="testing-place"><?= $i+1 ?></td><td><a href="?<?= $e(http_build_query(['view'=>'systems','q'=>$row['key']])) ?>"><strong><?= $e($row['key']) ?></strong></a></td><td><?= (int)$row['samples'] ?></td><?php foreach($defs as $j=>[$label,$field,$dec,$unit]): ?><td class="testing-points"><?= $e(bench_fmt($row['values'][$j],$dec).($row['values'][$j]!==null?$unit:'')) ?></td><?php endforeach; ?><td class="testing-points"><?= $e(bench_fmt($row['best'],$defs[0][2]).$defs[0][3]) ?></td></tr><?php endforeach; ?></tbody></table></div><?php
}
