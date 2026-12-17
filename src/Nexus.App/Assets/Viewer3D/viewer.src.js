// Copyright (c) NEXUS
// Licensed under the MIT License.
// 3D preview for NEXUS: bundled with esbuild into viewer.js (three.js, MIT).

import * as THREE from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { STLLoader } from 'three/examples/jsm/loaders/STLLoader.js';
import { OBJLoader } from 'three/examples/jsm/loaders/OBJLoader.js';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { PLYLoader } from 'three/examples/jsm/loaders/PLYLoader.js';
import { ThreeMFLoader } from 'three/examples/jsm/loaders/3MFLoader.js';

const params = new URLSearchParams(location.search);
const file = params.get('file') || '';
const dark = params.get('theme') !== 'light';
const info = document.getElementById('info');

const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true });
renderer.setPixelRatio(window.devicePixelRatio);
document.body.appendChild(renderer.domElement);

const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.01, 1e7);
const controls = new OrbitControls(camera, renderer.domElement);
controls.enableDamping = true;

scene.add(new THREE.HemisphereLight(0xffffff, dark ? 0x333333 : 0x888888, 1.6));
const sun = new THREE.DirectionalLight(0xffffff, 1.4);
scene.add(sun);

const material = new THREE.MeshStandardMaterial({ color: 0x9aa7b8, metalness: 0.1, roughness: 0.7, side: THREE.DoubleSide });

function resize() {
	const w = window.innerWidth, h = window.innerHeight;
	renderer.setSize(w, h, false);
	renderer.domElement.style.width = w + 'px';
	renderer.domElement.style.height = h + 'px';
	camera.aspect = w / Math.max(1, h);
	camera.updateProjectionMatrix();
}
window.addEventListener('resize', resize);
resize();

function show(object) {
	// Z-up formats (STL, 3MF, PLY from CAD) are turned to Y-up.
	const ext = file.split('.').pop().toLowerCase();
	if (ext === 'stl' || ext === '3mf' || ext === 'ply')
		object.rotation.x = -Math.PI / 2;
	scene.add(object);
	object.updateMatrixWorld(true);

	const box = new THREE.Box3().setFromObject(object);
	const size = box.getSize(new THREE.Vector3());
	const center = box.getCenter(new THREE.Vector3());
	const radius = Math.max(size.length() / 2, 1e-6);
	const distance = radius / Math.sin(THREE.MathUtils.degToRad(camera.fov / 2));
	camera.position.copy(center).add(new THREE.Vector3(1, 0.8, 1.2).normalize().multiplyScalar(distance));
	camera.near = distance / 1000;
	camera.far = distance * 100;
	camera.updateProjectionMatrix();
	controls.target.copy(center);
	sun.position.copy(camera.position);

	const grid = new THREE.GridHelper(radius * 4, 20, dark ? 0x555555 : 0xaaaaaa, dark ? 0x333333 : 0xdddddd);
	grid.position.set(center.x, box.min.y, center.z);
	scene.add(grid);

	let triangles = 0;
	object.traverse(o => {
		if (o.isMesh && o.geometry) {
			const g = o.geometry;
			triangles += g.index ? g.index.count / 3 : g.attributes.position.count / 3;
		}
	});
	const f = v => Number(v.toPrecision(4)).toLocaleString();
	info.textContent = `${f(size.x)} x ${f(size.z)} x ${f(size.y)}  |  ${Math.round(triangles).toLocaleString()} triangles`;
}

function fail(error) {
	info.textContent = String(error && error.message || error);
}

const url = 'https://nexus-model.files/' + encodeURIComponent(file);
const ext = file.split('.').pop().toLowerCase();
const meshOf = geometry => {
	geometry.computeVertexNormals();
	const m = geometry.hasAttribute('color') ? new THREE.MeshStandardMaterial({ vertexColors: true, side: THREE.DoubleSide }) : material;
	return new THREE.Mesh(geometry, m);
};

switch (ext) {
	case 'stl': new STLLoader().load(url, g => show(meshOf(g)), undefined, fail); break;
	case 'ply': new PLYLoader().load(url, g => show(meshOf(g)), undefined, fail); break;
	case 'obj':
		new OBJLoader().load(url, o => {
			o.traverse(c => { if (c.isMesh) c.material = material; });
			show(o);
		}, undefined, fail);
		break;
	case 'glb':
	case 'gltf': new GLTFLoader().load(url, g => show(g.scene), undefined, fail); break;
	case '3mf': new ThreeMFLoader().load(url, o => show(o), undefined, fail); break;
	default: fail('Format non pris en charge');
}

renderer.setAnimationLoop(() => {
	controls.update();
	renderer.render(scene, camera);
});
